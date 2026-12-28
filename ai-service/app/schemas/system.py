"""System status schemas."""

from typing import Literal

from pydantic import BaseModel


class SystemStatus(BaseModel):
    """Response model for GET /api/v1/system/status."""

    service: str
    version: str
    environment: str
    uptime_seconds: float
    embedding_model: str
    language_model: str
    language_model_configured: bool
    qdrant: Literal["available", "unauthorized", "unavailable"]
