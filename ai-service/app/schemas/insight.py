"""Schemas for the summary of operational metrics."""

from pydantic import BaseModel, Field

from app.schemas.rag import Evidence, Statement


class SummarizeRequest(BaseModel):
    """Metrics were computed by SQL Server. Sources are redacted text the user may read."""

    metrics: list[Evidence] = Field(min_length=1, max_length=60)
    sources: list[Evidence] = Field(default=[], max_length=20)


class SummarizeResponse(BaseModel):
    model: str
    patterns: list[Statement] = []
    root_causes: list[Statement] = []
    services: list[Statement] = []
    prevention: list[Statement] = []
    investigate: list[Statement] = []
    removed_statements: int = 0
