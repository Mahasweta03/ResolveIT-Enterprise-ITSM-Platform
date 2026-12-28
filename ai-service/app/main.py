"""FastAPI application factory.

Run with: uvicorn app.main:create_app --factory
"""

from contextlib import asynccontextmanager

import structlog
from fastapi import FastAPI

from app.api.v1 import documents_router, health_router, index_router, rag_router, system_router
from app.config import Settings, get_settings
from app.middleware import APIKeyMiddleware, RequestIDMiddleware, install_exception_handlers
from app.services.embeddings import create_embedder
from app.services.insight import Summarizer
from app.services.investigation import Investigator
from app.services.language_model import LanguageModel
from app.services.rag import RagEngine
from app.services.vector_index import VectorIndex
from app.utils.logging import configure_logging

logger = structlog.stdlib.get_logger("app")


def create_app(settings: Settings | None = None) -> FastAPI:
    settings = settings or get_settings()
    configure_logging(settings.log_level)

    @asynccontextmanager
    async def lifespan(_app: FastAPI):
        logger.info("service_started", version=settings.project_version, environment=settings.environment)
        yield
        await _app.state.index.close()
        await model.close()
        logger.info("service_stopped")

    # Interactive docs are for local development only.
    prefix = settings.api_v1_str
    docs_url = f"{prefix}/docs" if settings.environment == "development" else None
    openapi_url = f"{prefix}/openapi.json" if settings.environment == "development" else None
    app = FastAPI(
        title=settings.app_name,
        version=settings.project_version,
        docs_url=docs_url,
        redoc_url=None,
        openapi_url=openapi_url,
        lifespan=lifespan,
    )
    app.state.settings = settings
    app.state.index = VectorIndex(settings, create_embedder(settings))
    model = LanguageModel(settings)
    app.state.model = model
    app.state.rag = RagEngine(model)
    app.state.investigator = Investigator(model)
    app.state.summarizer = Summarizer(model)

    # No CORS: browsers must go through the ASP.NET Core API, never call this service.
    # The last middleware added is the outermost, so rejected requests also get a request ID.
    public_paths = {path for path in (f"{prefix}/health", docs_url, openapi_url) if path}
    app.add_middleware(
        APIKeyMiddleware, api_key=settings.api_key.get_secret_value(), public_paths=public_paths
    )
    app.add_middleware(RequestIDMiddleware)
    install_exception_handlers(app)

    app.include_router(health_router, prefix=prefix)
    app.include_router(system_router, prefix=prefix)
    app.include_router(documents_router, prefix=prefix)
    app.include_router(index_router, prefix=prefix)
    app.include_router(rag_router, prefix=prefix)
    return app
