"""Connectivity check for Qdrant."""

import httpx

from app.config import Settings


async def check_qdrant(settings: Settings) -> str:
    """Return available, unauthorized or unavailable. Never raises on a connection problem."""
    headers = {}
    if settings.qdrant_api_key:
        headers["api-key"] = settings.qdrant_api_key.get_secret_value()
    try:
        async with httpx.AsyncClient(timeout=settings.qdrant_timeout_seconds) as client:
            # /collections needs the key, unlike /readyz, so this also proves the key works.
            response = await client.get(f"{settings.qdrant_url.rstrip('/')}/collections", headers=headers)
    except httpx.HTTPError:
        return "unavailable"
    if response.status_code in (401, 403):
        return "unauthorized"
    return "available" if response.is_success else "unavailable"
