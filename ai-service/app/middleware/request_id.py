"""Request tracing: one ID per request, in every log line and in the response."""

import re
import time
import uuid

import structlog
from starlette.middleware.base import BaseHTTPMiddleware
from starlette.requests import Request

from app.utils import usage

HEADER = "X-Request-ID"
# Callers may supply an ID, but only a short, plain one: it is written to the logs.
_VALID_ID = re.compile(r"[A-Za-z0-9._-]{1,64}")
logger = structlog.stdlib.get_logger("app.request")


class RequestIDMiddleware(BaseHTTPMiddleware):
    async def dispatch(self, request: Request, call_next):
        supplied = request.headers.get(HEADER, "")
        request_id = supplied if _VALID_ID.fullmatch(supplied) else str(uuid.uuid4())
        request.state.request_id = request_id
        started = time.perf_counter()
        status_code = 500
        with structlog.contextvars.bound_contextvars(request_id=request_id), usage.collect() as used:
            try:
                response = await call_next(request)
                status_code = response.status_code
                response.headers[HEADER] = request_id
                response.headers[usage.HEADER] = used.to_header()
                return response
            finally:
                logger.info(
                    "request_completed",
                    method=request.method,
                    path=request.url.path,
                    status_code=status_code,
                    duration_ms=round((time.perf_counter() - started) * 1000, 1),
                )
