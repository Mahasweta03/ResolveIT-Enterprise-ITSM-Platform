"""API v1 package."""

from app.api.v1.health import router as health_router
from app.api.v1.system import router as system_router

__all__ = ["health_router", "system_router"]
