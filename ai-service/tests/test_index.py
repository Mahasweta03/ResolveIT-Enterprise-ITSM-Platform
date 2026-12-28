import asyncio
import json
import math
import os
import uuid

import httpx2
import openai
import pytest
from fastapi.testclient import TestClient
from qdrant_client import AsyncQdrantClient

from app.config import Settings
from app.main import create_app
from app.schemas.index import DocumentMetadata, IndexChunk, SearchRequest
from app.services.embeddings import LocalEmbedder, OpenAIEmbedder, create_embedder
from app.services.errors import DependencyError, DocumentError
from app.services.vector_index import BATCH_SIZE, VectorIndex

KEY = "test-key-that-is-at-least-32-characters"
FINANCE = uuid.uuid4()


def make_settings(**values) -> Settings:
    return Settings(_env_file=None, **{"api_key": KEY, "environment": "testing", "openai_api_key": None, "llm_api_key": None,
                                       "embedding_provider": "openai", "llm_provider": "openai",
                                       "embedding_dimensions": 8, **values})


class StubEmbedder(OpenAIEmbedder):
    """Replaces the network call. Vectors are letter counts: enough to test storage, not search quality."""

    def __init__(self, settings=None):
        super().__init__(settings or make_settings())
        self.calls: list[list[str]] = []
        self.fail_after: int | None = None

    async def embed(self, texts):
        if self.fail_after is not None and len(self.calls) >= self.fail_after:
            raise DependencyError("OpenAI could not be reached.")
        self.calls.append(texts)
        return [[1 + text.lower().count(letter) for letter in "aeiounst"] for text in texts]


def metadata(**values) -> DocumentMetadata:
    return DocumentMetadata(**{"title": "Guide", "file_type": "pdf", "category_id": uuid.uuid4(), "category": "Network",
                               "approval_status": "Approved", "access_level": "AllEmployees", **values})


def chunks(*texts: str) -> list[IndexChunk]:
    return [IndexChunk(id=uuid.uuid4(), index=i, text=text, page_number=i + 1) for i, text in enumerate(texts)]


def run(test):
    async def main():
        client = AsyncQdrantClient(":memory:")
        embedder = StubEmbedder()
        await test(VectorIndex(make_settings(), embedder, client), embedder, client)
    asyncio.run(main())


async def points(client, index, document_id=None):
    records, _ = await client.scroll(index.collection, limit=1000, with_payload=True)
    return [r for r in records if document_id is None or r.payload["document_id"] == str(document_id)]


def test_vectors_carry_the_metadata_but_not_the_text():
    async def test(index, embedder, client):
        document_id, items = uuid.uuid4(), chunks("Restart the gateway")
        result = await index.index_document(document_id, metadata(access_level="DepartmentOnly", department_id=FINANCE, department="Finance"), items)
        [record] = await points(client, index)
        assert uuid.UUID(record.id) == result.vectors[0].vector_id
        assert record.payload["chunk_id"] == str(items[0].id) == str(result.vectors[0].chunk_id)
        assert {**record.payload, "category_id": None, "chunk_id": None} == {
            "document_id": str(document_id), "chunk_id": None, "chunk_index": 0, "page_number": 1, "title": "Guide",
            "file_type": "pdf", "category_id": None, "category": "Network", "department_id": str(FINANCE),
            "department": "Finance", "approval_status": "Approved", "access_level": "DepartmentOnly",
            "team_id": None, "assignee_id": None,
            "source_type": "knowledge_document", "embedding_model": "text-embedding-3-small@8"}
        assert "gateway" not in json.dumps(record.payload)
    run(test)


def test_reindexing_embeds_only_changed_text_and_removes_old_vectors():
    async def test(index, embedder, client):
        document_id, other = uuid.uuid4(), uuid.uuid4()
        await index.index_document(other, metadata(), chunks("Unrelated"))
        first = await index.index_document(document_id, metadata(), chunks("one", "two", "three"))
        embedder.calls.clear()
        new_chunks = chunks("one", "changed")
        second = await index.index_document(document_id, metadata(title="New title"), new_chunks)
        assert embedder.calls == [["changed"]]
        assert (second.embedded_count, second.reused_count) == (1, 1)
        assert second.vectors[0].vector_id == first.vectors[0].vector_id
        stored = await points(client, index, document_id)
        assert {r.payload["chunk_id"] for r in stored} == {str(c.id) for c in new_chunks}
        assert {r.payload["title"] for r in stored} == {"New title"}
        assert len(await points(client, index, other)) == 1
    run(test)


def test_an_interrupted_index_continues_without_embedding_twice():
    async def test(index, embedder, client):
        document_id = uuid.uuid4()
        items = chunks(*[f"Text {i}" for i in range(BATCH_SIZE * 2 + 5)])
        embedder.fail_after = 1
        with pytest.raises(DependencyError):
            await index.index_document(document_id, metadata(), items)
        embedder.fail_after = None
        embedder.calls.clear()
        result = await index.index_document(document_id, metadata(), items)
        assert (result.reused_count, result.embedded_count) == (BATCH_SIZE, BATCH_SIZE + 5)
        assert len(await points(client, index, document_id)) == len(items)
    run(test)


def test_identical_text_is_embedded_once_but_keeps_separate_vectors():
    async def test(index, embedder, client):
        result = await index.index_document(uuid.uuid4(), metadata(), chunks("same", "same"))
        assert embedder.calls == [["same"]]
        assert len({v.vector_id for v in result.vectors}) == 2
    run(test)


def test_search_respects_approval_access_level_and_department():
    async def test(index, embedder, client):
        documents = {
            "everyone": metadata(), "staff": metadata(access_level="StaffOnly"),
            "finance": metadata(access_level="DepartmentOnly", department_id=FINANCE),
            "other": metadata(access_level="DepartmentOnly", department_id=uuid.uuid4()),
            "draft": metadata(approval_status="Draft"), "archived": metadata(approval_status="Archived")}
        ids = {name: uuid.uuid4() for name in documents}
        for name, item in documents.items():
            await index.index_document(ids[name], item, chunks("Reset the password"))

        async def visible(levels, department=None):
            hits = await index.search(SearchRequest(query="password", access_levels=levels, department_id=department))
            return {name for name in ids if ids[name] in {hit.document_id for hit in hits}}

        assert await visible(["AllEmployees"]) == {"everyone"}
        assert await visible(["AllEmployees"], FINANCE) == {"everyone", "finance"}
        assert await visible(["AllEmployees", "StaffOnly"]) == {"everyone", "staff"}
        assert await visible(["AllEmployees", "StaffOnly", "DepartmentOnly"]) == {"everyone", "staff", "finance", "other"}
        assert await visible([]) == set()

        # A status change only updates the metadata: nothing is embedded again.
        embedder.calls.clear()
        await index.index_document(ids["draft"], metadata(), chunks("Reset the password"))
        await index.index_document(ids["everyone"], metadata(approval_status="Archived"), chunks("Reset the password"))
        assert embedder.calls == []
        assert await visible(["AllEmployees"]) == {"draft"}
    run(test)


def test_incident_and_problem_scopes_are_enforced():
    async def test(index, embedder, client):
        mine, other = uuid.uuid4(), uuid.uuid4()
        records = {"team": {"team_id": mine}, "other": {"team_id": other}, "assigned": {"team_id": other, "assignee_id": "u1"},
                   "nobody": {}, "problem": {"source_type": "problem"},
                   "managers": {"source_type": "problem", "access_level": "ManagersOnly"}}
        ids = {name: uuid.uuid4() for name in records}
        for name, values in records.items():
            await index.index_document(ids[name], metadata(**{"source_type": "incident", "access_level": "StaffOnly", **values}),
                                       chunks("Restart the gateway"))

        async def visible(**scope):
            hits = await index.search(SearchRequest(query="gateway", **{"access_levels": [], **scope}))
            return {name for name in ids if ids[name] in {hit.document_id for hit in hits}}

        assert await visible() == set()
        assert await visible(access_levels=["AllEmployees", "StaffOnly"]) == set()  # Document rights give no incident rights.
        assert await visible(incidents={}) == set()
        assert await visible(incidents={"team_ids": [mine]}) == {"team"}
        assert await visible(incidents={"team_ids": [mine], "unassigned": True}) == {"team", "nobody"}
        assert await visible(incidents={"all": True}) == {"team", "other", "assigned", "nobody"}
        assert await visible(problem_levels=["StaffOnly"]) == {"problem"}
        assert await visible(problem_levels=["StaffOnly", "ManagersOnly"]) == {"problem", "managers"}
        [hit] = await index.search(SearchRequest(query="Restart the gateway", access_levels=[], problem_levels=["ManagersOnly"]))
        assert math.isclose(hit.similarity, 1, abs_tol=1e-5)
    run(test)


def test_exact_words_find_a_code_that_embeddings_miss():
    async def test(index, embedder, client):
        items = chunks("Error 0x80070005 means access was denied", "Printer paper is on floor two")
        await index.index_document(uuid.uuid4(), metadata(), items)
        embedder.embed = lambda texts: _constant()
        hits = await index.search(SearchRequest(query="0x80070005", access_levels=["AllEmployees"]))
        assert hits[0].chunk_id == items[0].id

    async def _constant():  # The same distance to every text, so only the word search can tell them apart.
        return [[1.0] * 8]
    run(test)


def test_filler_words_do_not_count_as_matches():
    async def test(index, embedder, client):
        items = chunks("Sign in to the portal", "Travel receipts are due monthly")
        await index.index_document(uuid.uuid4(), metadata(), items)

        async def constant(texts):
            return [[1.0] * 8]
        embedder.embed = constant
        hits = await index.search(SearchRequest(query="When do I need to hand in the travel receipts?", access_levels=["AllEmployees"]))
        assert hits[0].chunk_id == items[1].id
        assert len(await index.search(SearchRequest(query="what is it?", access_levels=["AllEmployees"]))) == 2
    run(test)


def test_a_new_model_gets_its_own_collection_and_old_vectors_are_removed():
    async def test(old, embedder, client):
        moved, waiting = uuid.uuid4(), uuid.uuid4()
        for document_id in (moved, waiting):
            await old.index_document(document_id, metadata(), chunks("Text"))
        settings = make_settings(embedding_model="text-embedding-3-large")
        new = VectorIndex(settings, StubEmbedder(settings), client)
        assert new.collection != old.collection
        await new.index_document(moved, metadata(), chunks("Text"))
        summary = await new.summary()
        assert summary.embedding_model == "text-embedding-3-large@8"
        assert (summary.documents, summary.outdated_document_ids) == ({moved: 1}, [waiting])
        await new.delete_document(waiting)
        assert await points(client, old) == []
    run(test)


def test_a_collection_with_the_wrong_size_is_refused():
    async def test(index, embedder, client):
        from qdrant_client import models
        await client.create_collection(index.collection, vectors_config={"dense": models.VectorParams(size=3, distance=models.Distance.COSINE)})
        with pytest.raises(DependencyError, match="wrong vector settings"):
            await index.index_document(uuid.uuid4(), metadata(), chunks("Text"))
    run(test)


def openai_embedder(responses: list[httpx2.Response]):
    requests = []

    def handler(request):
        requests.append(json.loads(request.content))
        return responses[min(len(requests), len(responses)) - 1]

    client = openai.AsyncOpenAI(api_key="x", max_retries=1, http_client=httpx2.AsyncClient(transport=httpx2.MockTransport(handler)))
    return OpenAIEmbedder(make_settings(embedding_dimensions=2), client), requests


def success(*vectors):
    data = [{"object": "embedding", "index": i, "embedding": v} for i, v in enumerate(vectors)]
    return httpx2.Response(200, json={"object": "list", "model": "m", "data": data[::-1], "usage": {"prompt_tokens": 1, "total_tokens": 1}})


def failure(status, code=None):
    return httpx2.Response(status, json={"error": {"message": "secret detail", "code": code}})


def test_embedder_retries_and_restores_the_order():
    embedder, requests = openai_embedder([failure(500), success([1.0, 0.0], [0.0, 1.0])])
    assert asyncio.run(embedder.embed(["a", "b"])) == [[1.0, 0.0], [0.0, 1.0]]
    assert len(requests) == 2
    assert (requests[1]["model"], requests[1]["dimensions"], requests[1]["input"]) == ("text-embedding-3-small", 2, ["a", "b"])


@pytest.mark.parametrize("response,error,message", [
    (failure(401), DependencyError, "rejected the API key"),
    (failure(429, "insufficient_quota"), DependencyError, "no remaining credit"),
    (failure(429, "credit_balance_exhausted"), DependencyError, "no remaining credit"),
    (failure(429), DependencyError, "limiting requests"),
    (failure(404), DependencyError, "cannot use the model"),
    (failure(500), DependencyError, "could not be reached"),
    (failure(400), DocumentError, "could not process"),
    (success([1.0, 2.0, 3.0]), DependencyError, "unexpected embedding size"),
])
def test_embedder_explains_failures_without_leaking_details(response, error, message):
    embedder, _ = openai_embedder([response])
    with pytest.raises(error, match=message) as caught:
        asyncio.run(embedder.embed(["a"]))
    assert "secret" not in str(caught.value)


def test_local_model_is_the_default_and_finds_text_by_meaning():
    pytest.importorskip("fastembed")
    settings = Settings(_env_file=None, api_key=KEY, environment="testing", qdrant_collection_prefix="local")

    async def main():
        index = VectorIndex(settings, create_embedder(settings), AsyncQdrantClient(":memory:"))
        assert isinstance(index.embedder, LocalEmbedder)
        assert index.embedder.version == "BAAI/bge-small-en-v1.5@384"
        items = chunks("If the VPN tunnel drops, restart the network gateway.", "Expense claims are due on the fifth day of each month.")
        await index.index_document(uuid.uuid4(), metadata(), items)
        for question, expected in (("My remote connection keeps disconnecting", 0), ("When do I hand in travel receipts?", 1)):
            assert (await index.search(SearchRequest(query=question, access_levels=["AllEmployees"])))[0].chunk_id == items[expected].id
        await index.close()
    asyncio.run(main())


def test_local_model_failure_is_explained_without_details(monkeypatch):
    embedder = LocalEmbedder(make_settings(embedding_provider="local"))
    monkeypatch.setattr(embedder, "_run", lambda texts: 1 / 0)
    with pytest.raises(DependencyError, match="local embedding model could not be used"):
        asyncio.run(embedder.embed(["a"]))
    monkeypatch.setattr(embedder, "_run", lambda texts: [[1.0]])
    with pytest.raises(DependencyError, match="unexpected embedding size"):
        asyncio.run(embedder.embed(["a"]))


def test_endpoints_validate_input_and_report_a_missing_key():
    settings = make_settings()
    app = create_app(settings)
    app.state.index = VectorIndex(settings, create_embedder(settings), AsyncQdrantClient(":memory:"))
    client = TestClient(app, headers={"X-API-Key": KEY})
    url = f"/api/v1/index/documents/{uuid.uuid4()}"
    body = {"metadata": metadata().model_dump(mode="json"), "chunks": [{"id": str(uuid.uuid4()), "index": 0, "text": "Text"}]}
    response = client.put(url, json=body)
    assert (response.status_code, response.json()["error"]) == (503, "dependency_error")
    assert "not configured" in response.json()["message"]
    body["chunks"][0]["text"] = "   "
    assert client.put(url, json=body).status_code == 422
    assert client.put(url, json={**body, "chunks": []}).status_code == 422
    assert client.delete(url).status_code == 204
    assert client.delete(url, headers={"X-API-Key": "wrong"}).status_code == 401


@pytest.mark.live
@pytest.mark.skipif(os.getenv("RUN_LIVE_TESTS") != "1", reason="set RUN_LIVE_TESTS=1 to call OpenAI and Qdrant")
def test_live_vector_is_found_by_meaning_and_leads_back_to_its_chunk():
    async def main():
        settings = Settings(environment="testing", qdrant_collection_prefix=f"livetest-{uuid.uuid4().hex[:8]}")
        index = VectorIndex(settings, create_embedder(settings))
        document_id = uuid.uuid4()
        items = chunks("If the VPN tunnel drops, restart the network gateway and sign in again.",
                       "Expense claims must be submitted before the fifth day of each month.",
                       "To change a forgotten password, open the self-service portal.")
        try:
            result = await index.index_document(document_id, metadata(), items)
            # None of these questions repeat the important words of the chunk they should find.
            for question, expected in [("My remote connection keeps disconnecting", 0),
                                       ("When do I need to hand in my travel receipts?", 1),
                                       ("I can't remember my login credentials", 2)]:
                best = (await index.search(SearchRequest(query=question, access_levels=["AllEmployees"])))[0]
                assert (best.document_id, best.chunk_id) == (document_id, items[expected].id), question
                assert best.vector_id == result.vectors[expected].vector_id
            [record] = await index._client.retrieve(index.collection, [str(result.vectors[0].vector_id)], with_vectors=True)
            assert len(record.vector["dense"]) == settings.embedding_dimensions
            assert math.isclose(math.hypot(*record.vector["dense"]), 1, abs_tol=1e-3)
            again = await index.index_document(document_id, metadata(), items)
            assert (again.embedded_count, again.reused_count) == (0, 3)
        finally:
            await index._client.delete_collection(index.collection)
            await index.close()
    asyncio.run(main())
