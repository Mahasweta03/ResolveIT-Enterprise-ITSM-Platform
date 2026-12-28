"""Replaces OpenAI in the end-to-end test. Not for any other use.

Embeddings come from a real local model. The chat model is a script: it rates sources by shared words and only copies
sentences from them. So it tests the whole pipeline, but says nothing about the quality of real answers.

pip install fastapi uvicorn fastembed
python -m uvicorn openai_stand_in:app --port 8301
"""

import json
import re
import time

from fastapi import FastAPI, HTTPException, Request
from fastembed import TextEmbedding

app = FastAPI()
model = TextEmbedding("BAAI/bge-small-en-v1.5")
seen: list[str] = []  # Everything that would have gone to OpenAI.


def words(text: str) -> set[str]:
    return {word for word in re.findall(r"[a-z0-9]+", text.lower()) if len(word) > 3}


def first_sentence(text: str) -> str:
    lines = [line for line in text.splitlines() if len(line) > 15]
    return (lines[0] if lines else text)[:120].strip()


def quote(source: dict) -> dict:
    return {"citations": [{"source_id": source["id"], "quote": first_sentence(source["text"])}], "text": first_sentence(source["text"])}


def rate(question: str, text: str) -> int:
    wanted = words(question)
    share = len(wanted & words(text)) / max(len(wanted), 1)
    return 3 if share >= 0.5 else 2 if share >= 0.3 else 0


def answer(kind: str, data: dict) -> dict:
    if kind == "_Understood":
        return {"question": data["question"], "keywords": []}
    if kind == "_Ratings":
        return {"ratings": [{"id": item["id"], "relevance": rate(data["question"], item["text"])} for item in data["sources"]]}
    if kind == "_DraftAnswer":
        return {"statements": [quote(item) for item in data["sources"]], "missing_information": [],
                "evidence_is_sufficient": bool(data["sources"])}
    if kind == "_Report":
        own, sources = data["incident"], data["sources"]
        return {"issue": quote(own), "symptoms": [quote(data["work_notes"])] if data["work_notes"] else [],
                "similarities": [quote(item) | {"past_incident_id": item["id"]} for item in sources],
                "causes": [], "steps": [quote(item) | {"explanation": "From a source.", "changes_system": False} for item in sources],
                "next_action": None, "escalation": [], "diagnostics": [], "missing_information": []}
    if kind == "_Checks":
        return {"checks": [{"statement": item["statement"], "supported": True, "answers_question": True, "relevant": True}
                           for item in data["statements"]]}
    raise HTTPException(400, f"The stand-in does not know {kind}.")


@app.post("/v1/embeddings")
async def embeddings(request: Request):
    body = await request.json()
    texts = body["input"] if isinstance(body["input"], list) else [body["input"]]
    seen.extend(texts)
    tokens = sum(len(text) // 4 for text in texts)
    return {"object": "list", "model": body["model"], "usage": {"prompt_tokens": tokens, "total_tokens": tokens},
            "data": [{"object": "embedding", "index": index, "embedding": [float(value) for value in vector]}
                     for index, vector in enumerate(model.embed(texts))]}


@app.post("/v1/chat/completions")
async def chat(request: Request):
    body = await request.json()
    text = body["messages"][1]["content"]
    seen.append(text)
    result = answer(body["response_format"]["json_schema"]["name"], json.loads(text))
    return {"id": "stand-in", "object": "chat.completion", "created": int(time.time()), "model": body["model"],
            "usage": {"prompt_tokens": 100, "completion_tokens": 20, "total_tokens": 120},
            "choices": [{"index": 0, "finish_reason": "stop", "message": {"role": "assistant", "content": json.dumps(result)}}]}


@app.get("/seen")
def get_seen() -> list[str]:
    return seen
