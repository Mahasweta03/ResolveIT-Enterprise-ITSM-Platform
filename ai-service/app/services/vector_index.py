"""The Qdrant index: one collection for each embedding model, one point for each chunk.

Points hold metadata but no document text. SQL Server is the source of truth for content and access.
"""

import asyncio
import hashlib
import re
import uuid
import zlib
from collections import Counter
from contextlib import asynccontextmanager

import structlog
from qdrant_client import AsyncQdrantClient, models

from app.config import Settings
from app.schemas.index import (DocumentMetadata, IncidentScope, IndexChunk, IndexDocumentResponse, IndexedVector, IndexSummary,
                               SearchHit, SearchRequest)
from app.services.embeddings import Embedder
from app.services.errors import DependencyError, DocumentError
from app.utils import usage

# Chunks have at most 2,000 characters, so 50 stay below the 300,000 tokens OpenAI allows per request.
BATCH_SIZE = 50
DENSE, WORDS = "dense", "words"  # Meaning, and exact words such as error codes and product names.
_VECTOR_NAMESPACE = uuid.UUID("6f1d8f0e-52a5-4b0c-9a55-3b1f2f6f6c11")
_INDEXED_FIELDS = ("document_id", "source_type", "approval_status", "access_level", "department_id", "category_id",
                   "team_id", "assignee_id")

logger = structlog.stdlib.get_logger("app.index")


def vector_id(document_id: uuid.UUID, version: str, index: int, text: str) -> uuid.UUID:
    """The same text at the same place, with the same model, always has the same ID."""
    digest = hashlib.sha256(text.encode()).hexdigest()
    return uuid.uuid5(_VECTOR_NAMESPACE, f"{document_id}|{version}|{index}|{digest}")


# Without this, a text could rank high only because it shares words such as "in" and "to" with the question.
_FILLER_WORDS = frozenset("""a about after all also am an and any are as at be been before but by can could did do does for from get
had has have he her here him his how i if in into is it its just may me my need no not of on or our she should so some than that the
their them then there these they this those to us was we were what when where which who why will with would you your""".split())


def word_vector(text: str) -> models.SparseVector:
    """BM25 word weights. Qdrant adds the part that makes rare words count more."""
    words = (word for word in re.findall(r"\w+", text.lower()) if word not in _FILLER_WORDS)
    counts = Counter(zlib.crc32(word.encode()) for word in words)
    return models.SparseVector(indices=list(counts), values=[count * 2.2 / (count + 1.2) for count in counts.values()])


def _match(field: str, value) -> models.FieldCondition:
    return models.FieldCondition(key=field, match=models.MatchValue(value=str(value)))


def _incident_filter(scope: IncidentScope) -> models.Filter | None:
    incident = _match("source_type", "incident")
    if scope.all:
        return models.Filter(must=[incident])
    readable: list = []
    if scope.team_ids:
        readable.append(models.FieldCondition(
            key="team_id", match=models.MatchAny(any=[str(team) for team in scope.team_ids])))
    if scope.unassigned:
        readable.append(models.Filter(must=[models.IsEmptyCondition(is_empty=models.PayloadField(key=field))
                                            for field in ("team_id", "assignee_id")]))
    return models.Filter(must=[incident], should=readable) if readable else None


class VectorIndex:
    def __init__(self, settings: Settings, embedder: Embedder, client: AsyncQdrantClient | None = None):
        key = settings.qdrant_api_key.get_secret_value() if settings.qdrant_api_key else None
        self._client = client or AsyncQdrantClient(
            url=settings.qdrant_url, api_key=key or None, timeout=30, check_compatibility=False)
        self._embedder = embedder
        self._prefix = f"{settings.qdrant_collection_prefix}__"
        # A new model gets its own collection, because vectors from different models cannot be mixed.
        self.collection = self._prefix + re.sub(r"[^A-Za-z0-9]+", "-", embedder.version) + "-hybrid"
        self._ready = False
        self._lock = asyncio.Lock()

    @property
    def embedder(self) -> Embedder:
        return self._embedder

    async def index_document(self, document_id: uuid.UUID, metadata: DocumentMetadata,
                             chunks: list[IndexChunk]) -> IndexDocumentResponse:
        version = self._embedder.version
        ids = [vector_id(document_id, version, chunk.index, chunk.text) for chunk in chunks]
        if len(set(ids)) != len(ids):
            raise DocumentError("Two chunks have the same position.")
        embedded = 0
        async with self._qdrant():
            await self._ensure_collection()
            # Each batch is saved before the next one starts, so a retry continues where this attempt stopped.
            for start in range(0, len(chunks), BATCH_SIZE):
                embedded += await self._index_batch(
                    document_id, metadata, chunks[start:start + BATCH_SIZE], ids[start:start + BATCH_SIZE])
            # Only now remove old vectors: earlier text, or an earlier model.
            await self._delete(document_id, keep=ids)
        logger.info("document_indexed", document_id=str(document_id), chunks=len(chunks), embedded=embedded)
        return IndexDocumentResponse(
            embedding_model=version, embedded_count=embedded, reused_count=len(chunks) - embedded,
            vectors=[IndexedVector(chunk_id=chunk.id, vector_id=point) for chunk, point in zip(chunks, ids)])

    async def _index_batch(self, document_id, metadata, chunks, ids) -> int:
        existing = await self._client.retrieve(
            self.collection, [str(point) for point in ids], with_payload=False, with_vectors=[DENSE])
        vectors = {uuid.UUID(str(record.id)): record.vector[DENSE] for record in existing}
        # Identical text within the batch is only embedded once.
        missing = list(dict.fromkeys(chunk.text for chunk, point in zip(chunks, ids) if point not in vectors))
        new = dict(zip(missing, await self._embedder.embed(missing))) if missing else {}
        shared = {**metadata.model_dump(mode="json"), "document_id": str(document_id),
                  "embedding_model": self._embedder.version}
        await self._client.upsert(self.collection, [
            models.PointStruct(
                id=str(point), vector={DENSE: vectors[point] if point in vectors else new[chunk.text],
                                       WORDS: word_vector(chunk.text)},
                payload={**shared, "chunk_id": str(chunk.id), "chunk_index": chunk.index, "page_number": chunk.page_number})
            for chunk, point in zip(chunks, ids)], wait=True)
        return sum(point not in vectors for point in ids)

    async def delete_document(self, document_id: uuid.UUID) -> None:
        async with self._qdrant():
            await self._delete(document_id)

    async def _delete(self, document_id: uuid.UUID, keep: list[uuid.UUID] | None = None) -> None:
        for name in await self._collections():
            kept = keep if name == self.collection else None
            await self._client.delete(name, points_selector=models.FilterSelector(filter=models.Filter(
                must=[_match("document_id", document_id)],
                must_not=[models.HasIdCondition(has_id=[str(point) for point in kept])] if kept else None)), wait=True)

    async def summary(self) -> IndexSummary:
        async with self._qdrant():
            await self._ensure_collection()
            counts: dict[str, dict[str, int]] = {}
            for name in await self._collections():
                facet = await self._client.facet(name, key="document_id", limit=1_000_000, exact=True)
                counts[name] = {str(hit.value): hit.count for hit in facet.hits}
        current = counts.pop(self.collection, {})
        outdated = {document_id for documents in counts.values() for document_id in documents}
        return IndexSummary(embedding_model=self._embedder.version, documents=current,
                            outdated_document_ids=sorted(outdated))

    async def search(self, request: SearchRequest) -> list[SearchHit]:
        levels = [level for level in request.access_levels if level != "DepartmentOnly"]
        readers: list = []
        if levels:
            readers.append(models.FieldCondition(key="access_level", match=models.MatchAny(any=levels)))
        if "DepartmentOnly" in request.access_levels:  # All departments: for administrators.
            readers.append(_match("access_level", "DepartmentOnly"))
        elif request.department_id:
            readers.append(models.Filter(must=[
                _match("access_level", "DepartmentOnly"), _match("department_id", request.department_id)]))
        allowed = []
        if readers:
            allowed.append(models.Filter(must=[_match("source_type", "knowledge_document")], should=readers))
        if request.incidents:
            scope = _incident_filter(request.incidents)
            if scope:
                allowed.append(scope)
        if request.problem_levels:
            allowed.append(models.Filter(must=[_match("source_type", "problem"), models.FieldCondition(
                key="access_level", match=models.MatchAny(any=request.problem_levels))]))
        if not allowed:
            return []
        permitted = models.Filter(must=[_match("approval_status", "Approved")], should=allowed)
        depth = max(30, request.limit * 2)
        [query] = await self._embedder.embed([request.query])
        searches = [models.Prefetch(query=query, using=DENSE, limit=depth, filter=permitted)]
        if (words := word_vector(request.query)).indices:
            searches.append(models.Prefetch(query=words, using=WORDS, limit=depth, filter=permitted))
        async with self._qdrant(), usage.timed("vector_search_ms"):
            await self._ensure_collection()
            result = await self._client.query_points(
                self.collection, limit=request.limit, with_payload=["document_id", "chunk_id", "source_type"],
                # Both searches use the filter. Reciprocal rank fusion then merges the two result lists.
                prefetch=searches, query=models.FusionQuery(fusion=models.Fusion.RRF))
            found = [point.id for point in result.points]
            similar = await self._client.query_points(
                self.collection, query=query, using=DENSE, limit=len(found), with_payload=False,
                query_filter=models.Filter(must=[models.HasIdCondition(has_id=found)])) if found else None
        similarity = {point.id: point.score for point in similar.points} if similar else {}
        return [SearchHit(vector_id=point.id, score=point.score, similarity=similarity.get(point.id, 0), **point.payload)
                for point in result.points]

    async def _collections(self) -> list[str]:
        found = await self._client.get_collections()
        return [item.name for item in found.collections if item.name.startswith(self._prefix)]

    async def _ensure_collection(self) -> None:
        async with self._lock:
            if self._ready:
                return
            if not await self._client.collection_exists(self.collection):
                await self._client.create_collection(
                    self.collection,
                    vectors_config={DENSE: models.VectorParams(size=self._embedder.dimensions, distance=models.Distance.COSINE)},
                    sparse_vectors_config={WORDS: models.SparseVectorParams(modifier=models.Modifier.IDF)})
                logger.info("collection_created", collection=self.collection)
            vectors = (await self._client.get_collection(self.collection)).config.params.vectors
            dense = vectors.get(DENSE) if isinstance(vectors, dict) else None
            if dense is None or (dense.size, dense.distance) != (self._embedder.dimensions, models.Distance.COSINE):
                raise DependencyError(f"The Qdrant collection {self.collection} has the wrong vector settings.")
            for field in _INDEXED_FIELDS:  # Does nothing if the index exists.
                await self._client.create_payload_index(
                    self.collection, field, field_schema=models.PayloadSchemaType.KEYWORD, wait=True)
            self._ready = True

    @asynccontextmanager
    async def _qdrant(self):
        try:
            yield
        except (DependencyError, DocumentError):
            raise
        except Exception as error:
            # The client raises several unrelated types. Check the collection again next time, in case it was removed.
            self._ready = False
            logger.error("vector_store_failed", error_type=type(error).__name__, exc_info=error)
            raise DependencyError("The vector database could not complete the request.") from error

    async def close(self) -> None:
        await self._client.close()
        await self._embedder.close()
