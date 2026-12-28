import asyncio
import json
from pathlib import Path

import pytest
from pydantic import ValidationError
from qdrant_client import AsyncQdrantClient

from app.schemas.rag import AnswerResponse, Citation, Statement, UnderstandResponse
from app.services.errors import DependencyError
from app.services.vector_index import VectorIndex
from evaluation import run as evaluation
from evaluation.metrics import best_precision_at_k, fact_coverage, mean, precision_at_k, recall_at_k, reciprocal_rank, unique
from tests.test_index import StubEmbedder, make_settings


def test_ranking_metrics_match_values_calculated_by_hand():
    ranked, relevant = unique(["b", "a", "b", "c", "d"]), {"a", "d"}
    assert ranked == ["b", "a", "c", "d"]
    assert (precision_at_k(ranked, relevant, 1), precision_at_k(ranked, relevant, 2), precision_at_k(ranked, relevant, 5)) == (0, 0.5, 0.4)
    assert (recall_at_k(ranked, relevant, 1), recall_at_k(ranked, relevant, 3), recall_at_k(ranked, relevant, 4)) == (0, 0.5, 1)
    assert (reciprocal_rank(ranked, relevant), reciprocal_rank(ranked, {"x"})) == (0.5, 0)
    assert best_precision_at_k({"a"}, 5) == 0.2
    assert fact_coverage("Restart  the Gateway", [["restart the gateway"], ["reboot", "badge"]]) == 0.5
    assert mean([]) is None


def test_answer_scores_separate_wrong_answers_from_wrong_silence_and_failures():
    rows = [
        {"expected": ["a"], "answered": True, "cited": ["a", "b"], "fact_coverage": 1.0},
        {"expected": ["a"], "answered": False, "cited": [], "fact_coverage": 0.0},
        {"expected": [], "answered": False, "cited": []},
        {"expected": [], "answered": True, "cited": ["b"]},
        {"expected": ["a"], "error": "timeout"}]
    scores = evaluation.answer_scores(rows)
    assert scores == {"questions": 4, "failed_calls": 1, "answered_when_possible": 0.5, "abstained_when_needed": 0.5,
                      "abstention_accuracy": 0.5, "citation_correctness": 0.5, "citations": 2, "fact_coverage": 1.0}


def test_sample_dataset_is_valid_and_broken_ones_are_refused():
    text = Path(evaluation.__file__).with_name("dataset.json").read_text(encoding="utf-8")
    dataset = evaluation.Dataset.model_validate_json(text)
    assert sum(not item.expected for item in dataset.questions) >= 5
    # Every expected fact must really be in an expected document, or the score would be wrong.
    texts = {item.id: item.text for item in dataset.documents}
    for item in dataset.questions:
        if item.expected:
            assert fact_coverage(" ".join(texts[i] for i in item.expected), item.facts) == 1, item.id
    broken = json.loads(text)
    broken["questions"][0]["expected"] = ["missing"]
    with pytest.raises(ValidationError):
        evaluation.Dataset.model_validate(broken)


DATASET = evaluation.Dataset.model_validate({"name": "t", "documents": [
    {"id": "tea", "title": "Tea", "text": "Tea tea tea tea tea"}, {"id": "soup", "title": "Soup", "text": "Soup soup soup soup"}],
    "questions": [{"id": "1", "question": "tea tea", "expected": ["tea"], "facts": [["tea"]]},
                  {"id": "2", "question": "soup soup", "expected": []}]})


class StubModel:
    model = "stub"


def run_evaluation(model, monkeypatch=None, engine=None):
    if engine:
        monkeypatch.setattr(evaluation, "RagEngine", lambda _: engine)

    async def main():
        return await evaluation.evaluate(DATASET, VectorIndex(make_settings(), StubEmbedder(), AsyncQdrantClient(":memory:")), model, None)
    return asyncio.run(main())


def test_without_a_model_only_search_is_measured():
    report = run_evaluation(None)
    assert report["measured"]["retrieval"]["mrr"] == 1
    assert (report["measured"]["answers"], report["estimated"]) == (None, None)
    text = evaluation.to_markdown(report)
    assert "Not measured. No language model was used." in text and "| fact coverage" not in text


def test_an_unavailable_model_gives_no_answer_scores(monkeypatch):
    class Engine:
        async def understand(self, request):
            raise DependencyError("The OpenAI account has no remaining credit.")
    report = run_evaluation(StubModel(), monkeypatch, Engine())
    assert (report["measured"]["retrieval"]["questions"], report["measured"]["answers"]) == (1, None)
    assert "no remaining credit" in evaluation.to_markdown(report)


def test_answers_are_compared_with_the_expected_documents(monkeypatch):
    class Engine:
        async def understand(self, request):
            return UnderstandResponse(question=request.question, search_query=request.question + " drink")

        async def answer(self, request):
            best = request.evidence[0]
            return AnswerResponse(model="stub", outcome="answered", used_sources=[best.id], statements=[
                Statement(text="It is tea.", citations=[Citation(evidence_id=best.id, quote=best.text)])])
    report = run_evaluation(StubModel(), monkeypatch, Engine())
    scores = report["measured"]["answers"]
    assert (scores["citation_correctness"], scores["fact_coverage"], scores["abstained_when_needed"], scores["abstention_accuracy"]) == (1, 1, 0, 0.5)
    assert report["measured"]["retrieval_with_keywords"]["questions"] == 1
