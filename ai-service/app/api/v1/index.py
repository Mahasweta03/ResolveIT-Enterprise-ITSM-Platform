"""Vector index endpoints: index, update, delete and search."""

from uuid import UUID

from fastapi import APIRouter, Request, status

from app.schemas.index import (IndexDocumentRequest, IndexDocumentResponse, IndexSummary,
                               SearchRequest, SearchResponse)
from app.services.vector_index import VectorIndex

router = APIRouter(prefix="/index", tags=["Index"])


def _index(request: Request) -> VectorIndex:
    return request.app.state.index


@router.get("/documents", response_model=IndexSummary)
async def list_documents(request: Request) -> IndexSummary:
    return await _index(request).summary()


@router.put("/documents/{document_id}", response_model=IndexDocumentResponse)
async def index_document(request: Request, document_id: UUID, body: IndexDocumentRequest) -> IndexDocumentResponse:
    """Embed and store all chunks of a document, replacing its earlier vectors. Safe to repeat."""
    return await _index(request).index_document(document_id, body.metadata, body.chunks)


@router.delete("/documents/{document_id}", status_code=status.HTTP_204_NO_CONTENT)
async def delete_document(request: Request, document_id: UUID) -> None:
    await _index(request).delete_document(document_id)


@router.post("/search", response_model=SearchResponse)
async def search(request: Request, body: SearchRequest) -> SearchResponse:
    index = _index(request)
    return SearchResponse(embedding_model=index.embedder.version, hits=await index.search(body))
