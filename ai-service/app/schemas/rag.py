"""Question answering schemas."""

from typing import Annotated, Literal

from pydantic import BaseModel, Field, StringConstraints


class Evidence(BaseModel):
    """Text the caller has already authorized for this user."""

    id: Annotated[str, StringConstraints(pattern=r"^[A-Za-z0-9-]{1,40}$")]
    title: str
    text: Annotated[str, StringConstraints(min_length=1, max_length=4000)]


Question = Annotated[str, StringConstraints(strip_whitespace=True, min_length=1, max_length=1000)]


class UnderstandRequest(BaseModel):
    question: Question
    # The user's own earlier questions, oldest first. Earlier answers are never accepted: they are not evidence.
    previous_questions: list[Question] = Field(default=[], max_length=10)


class UnderstandResponse(BaseModel):
    question: str  # Can be understood without the conversation.
    search_query: str


class AnswerRequest(BaseModel):
    question: Question
    evidence: list[Evidence] = Field(max_length=40)  # In retrieval order, best first.


class Citation(BaseModel):
    evidence_id: str
    quote: str


class Statement(BaseModel):
    text: str
    citations: list[Citation]


Relevance = Literal["direct", "partial"]


class AnswerResponse(BaseModel):
    """Every statement has a quote that was found in the evidence, and passed a check that the quote supports it."""

    model: str
    outcome: Literal["answered", "no_evidence", "insufficient_evidence", "unverified"]
    statements: list[Statement] = []
    relevance: dict[str, Relevance] = {}
    missing_information: list[str] = []
    removed_statements: int = 0
    used_sources: list[str] = []  # Every source the answer was written from, also if it was not cited.
