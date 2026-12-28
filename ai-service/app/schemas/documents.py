"""Document extraction schemas."""

from typing import Literal

from pydantic import BaseModel

FileType = Literal["pdf", "docx", "txt"]


class ChunkMetadata(BaseModel):
    section: str | None = None
    page_end: int | None = None
    character_count: int


class DocumentChunk(BaseModel):
    index: int
    text: str
    page_number: int | None = None
    metadata: ChunkMetadata


class ExtractedMetadata(BaseModel):
    title: str | None = None
    author: str | None = None


class ExtractedDocument(BaseModel):
    """Response model for POST /api/v1/documents/extract."""

    page_count: int | None
    character_count: int
    metadata: ExtractedMetadata
    chunks: list[DocumentChunk]
