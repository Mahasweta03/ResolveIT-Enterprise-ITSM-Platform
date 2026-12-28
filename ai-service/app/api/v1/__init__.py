"""API v1 package."""

from app.api.v1.documents import router as documents_router
from app.api.v1.health import router as health_router
from app.api.v1.index import router as index_router
from app.api.v1.rag import router as rag_router
from app.api.v1.system import router as system_router

__all__ = ["documents_router", "health_router", "index_router", "rag_router", "system_router"]
