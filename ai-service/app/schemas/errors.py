"""Error envelopes shared by all endpoints."""

from datetime import datetime, timezone

from pydantic import BaseModel, Field


class ErrorEnvelope(BaseModel):
    """Standard error response."""

    error: str = Field(..., description="Machine-readable error type")
    message: str = Field(..., description="Human-readable description")
    request_id: str | None = Field(None, description="Request ID for tracing")
    timestamp: datetime = Field(default_factory=lambda: datetime.now(timezone.utc))


class FieldError(BaseModel):
    field: str
    message: str


class ValidationErrorEnvelope(ErrorEnvelope):
    """Error response for a request that fails validation."""

    error: str = "validation_error"
    details: list[FieldError] = []
