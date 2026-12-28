"""POST /api/v1/documents/extract: turn an uploaded file into text chunks. Nothing is stored."""

from fastapi import APIRouter, HTTPException, Request
from starlette.concurrency import run_in_threadpool

from app.schemas.documents import ExtractedDocument, FileType
from app.services.chunking import chunk_blocks
from app.services.extraction import extract

router = APIRouter(prefix="/documents", tags=["Documents"])


@router.post("/extract", response_model=ExtractedDocument)
async def extract_document(request: Request, file_type: FileType) -> ExtractedDocument:
    """The request body is the raw file."""
    limit = request.app.state.settings.max_document_bytes
    data = bytearray()
    async for part in request.stream():
        data += part
        if len(data) > limit:
            raise HTTPException(413, "The document is too large")
    return await run_in_threadpool(_process, bytes(data), file_type)


def _process(data: bytes, file_type: FileType) -> ExtractedDocument:
    extraction = extract(data, file_type)
    return ExtractedDocument(
        page_count=extraction.page_count,
        character_count=sum(len(block.text) for block in extraction.blocks),
        metadata=extraction.metadata,
        chunks=chunk_blocks(extraction.blocks),
    )
