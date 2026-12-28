"""Incident investigation schemas."""

from pydantic import BaseModel, Field

from app.schemas.rag import Evidence, Relevance, Statement


class InvestigateRequest(BaseModel):
    """All text is already authorized for this user and redacted by the caller."""

    incident: Evidence
    work_notes: Evidence | None = None
    evidence: list[Evidence] = Field(max_length=40)  # In retrieval order, best first.


class Similarity(Statement):
    source_id: str


class Cause(Statement):
    missing_information: list[str]


class Step(Statement):
    explanation: str
    changes_system: bool


class InvestigateResponse(BaseModel):
    """Every statement with citations passed the quote check and the support check. The plain lists are only suggestions."""

    model: str
    issue: Statement | None = None
    symptoms: list[Statement] = []
    similarities: list[Similarity] = []
    causes: list[Cause] = []
    steps: list[Step] = []
    next_action: Statement | None = None
    escalation: list[Statement] = []
    diagnostics: list[str] = []
    missing_information: list[str] = []
    relevance: dict[str, Relevance] = {}  # Every source that was rated useful, cited or not.
    removed_statements: int = 0
