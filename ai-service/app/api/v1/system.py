"""GET /api/v1/system/status: authenticated status, including Qdrant connectivity."""

import time

from fastapi import APIRouter, Request

from app.schemas import SystemStatus
from app.services.qdrant_status import check_qdrant

router = APIRouter(tags=["System"])
_started = time.monotonic()


@router.get("/system/status", response_model=SystemStatus)
async def system_status(request: Request) -> SystemStatus:
    settings = request.app.state.settings
    return SystemStatus(
        service=settings.app_name,
        version=settings.project_version,
        environment=settings.environment,
        uptime_seconds=round(time.monotonic() - _started, 1),
        qdrant=await check_qdrant(settings),
    )
