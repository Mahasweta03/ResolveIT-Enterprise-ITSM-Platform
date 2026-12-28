"""Vector index schemas."""

from typing import Annotated, Literal
from uuid import UUID

from pydantic import BaseModel, Field, StringConstraints

ApprovalStatus = Literal["Draft", "PendingApproval", "Approved", "Rejected", "Archived"]
AccessLevel = Literal["AllEmployees", "StaffOnly", "DepartmentOnly", "ManagersOnly"]
# Extraction limits chunks to 1,800 characters, which always fits the model's 8,192 token limit.
SourceType = Literal["knowledge_document", "incident", "problem"]
ChunkText = Annotated[str, StringConstraints(strip_whitespace=True, min_length=1, max_length=2000)]


class DocumentMetadata(BaseModel):
    """Copied to every vector of a document, so searches can be filtered."""

    source_type: SourceType = "knowledge_document"
    title: str
    file_type: str | None = None
    category_id: UUID | None = None
    category: str | None = None
    department_id: UUID | None = None
    department: str | None = None
    approval_status: ApprovalStatus
    access_level: AccessLevel
    # Incidents only.
    team_id: UUID | None = None
    assignee_id: str | None = None


class IndexChunk(BaseModel):
    id: UUID
    index: int
    text: ChunkText
    page_number: int | None = None


class IndexDocumentRequest(BaseModel):
    metadata: DocumentMetadata
    chunks: list[IndexChunk] = Field(min_length=1, max_length=20_000)


class IndexedVector(BaseModel):
    chunk_id: UUID
    vector_id: UUID


class IndexDocumentResponse(BaseModel):
    embedding_model: str
    vectors: list[IndexedVector]
    embedded_count: int
    reused_count: int


class IndexSummary(BaseModel):
    """Vector counts by document. Old models' vectors are listed separately."""

    embedding_model: str
    documents: dict[UUID, int]
    outdated_document_ids: list[UUID]


class IncidentScope(BaseModel):
    """The incidents one user may read. A match on any field is enough."""

    all: bool = False
    team_ids: list[UUID] = Field([], max_length=1000)
    unassigned: bool = False


class SearchRequest(BaseModel):
    """What this user may search. The caller must still check access before using any result."""

    query: Annotated[str, StringConstraints(strip_whitespace=True, min_length=1, max_length=2000)]
    limit: int = Field(10, ge=1, le=100)
    access_levels: list[AccessLevel]
    department_id: UUID | None = None
    incidents: IncidentScope | None = None
    problem_levels: list[AccessLevel] = []


class SearchHit(BaseModel):
    vector_id: UUID
    source_type: SourceType
    document_id: UUID
    chunk_id: UUID
    score: float  # From combining both searches. Only gives the order.
    similarity: float  # Cosine similarity of the meaning.


class SearchResponse(BaseModel):
    embedding_model: str
    hits: list[SearchHit]
