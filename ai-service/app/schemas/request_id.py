"""
ResolveIT AI Service — Request ID schema.
"""

from pydantic import BaseModel, Field
from datetime import datetime
import uuid


class RequestID(BaseModel):
    """Generated request ID model."""

    id: str = Field(
        default_factory=lambda: str(uuid.uuid4()),
        description="Unique request identifier",
    )
    created_at: datetime = Field(
        default_factory=datetime.utcnow,
        description="Timestamp when the request ID was generated",
    )
