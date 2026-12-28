"""Centralized exception handling: every failure returns the same JSON envelope."""

import structlog
from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from starlette.exceptions import HTTPException
from starlette.responses import JSONResponse

from app.schemas.errors import ErrorEnvelope, FieldError, ValidationErrorEnvelope
from app.services.errors import DependencyError, DocumentError

logger = structlog.stdlib.get_logger("app")


def _respond(status_code: int, envelope: ErrorEnvelope, headers: dict[str, str] | None = None) -> JSONResponse:
    headers = dict(headers or {})
    if envelope.request_id:
        headers["X-Request-ID"] = envelope.request_id
    return JSONResponse(envelope.model_dump(mode="json"), status_code=status_code, headers=headers)


def _request_id(request: Request) -> str | None:
    return getattr(request.state, "request_id", None)


def error_response(request: Request, status_code: int, error: str, message: str,
                   headers: dict[str, str] | None = None) -> JSONResponse:
    envelope = ErrorEnvelope(error=error, message=message, request_id=_request_id(request))
    return _respond(status_code, envelope, headers)


def install_exception_handlers(app: FastAPI) -> None:
    @app.exception_handler(HTTPException)
    async def http_error(request: Request, exc: HTTPException):
        return error_response(request, exc.status_code, "http_error", str(exc.detail), exc.headers)

    @app.exception_handler(RequestValidationError)
    async def validation_error(request: Request, exc: RequestValidationError):
        # Report where and why, but never echo the submitted value back.
        details = [FieldError(field=".".join(map(str, e["loc"])), message=e["msg"]) for e in exc.errors()]
        return _respond(422, ValidationErrorEnvelope(
            message="The request is not valid", request_id=_request_id(request), details=details))

    @app.exception_handler(DocumentError)
    async def document_error(request: Request, exc: DocumentError):
        return error_response(request, 422, "document_error", str(exc))

    @app.exception_handler(DependencyError)
    async def dependency_error(request: Request, exc: DependencyError):
        return error_response(request, 503, "dependency_error", str(exc))

    @app.exception_handler(Exception)
    async def unhandled_error(request: Request, exc: Exception):
        logger.error("unhandled_exception", request_id=_request_id(request), exc_info=exc)
        return error_response(request, 500, "internal_server_error", "An unexpected error occurred")
