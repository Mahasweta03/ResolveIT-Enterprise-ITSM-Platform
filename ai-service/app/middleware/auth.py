"""Service-to-service authentication using the X-API-Key header."""

import hmac

from starlette.middleware.base import BaseHTTPMiddleware
from starlette.requests import Request

from app.middleware.exceptions import error_response


class APIKeyMiddleware(BaseHTTPMiddleware):
    """Reject every request without the key, except for explicitly public paths."""

    def __init__(self, app, api_key: str, public_paths: set[str]):
        super().__init__(app)
        self._api_key = api_key.encode()
        self._public_paths = public_paths

    async def dispatch(self, request: Request, call_next):
        if request.url.path not in self._public_paths:
            supplied = request.headers.get("X-API-Key", "").encode()
            if not hmac.compare_digest(supplied, self._api_key):
                return error_response(request, 401, "authentication_error", "Invalid or missing API key")
        return await call_next(request)
