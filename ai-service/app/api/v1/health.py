"""GET /api/v1/health: public liveness probe, independent of other services."""

from fastapi import APIRouter

from app.schemas import HealthCheck, HealthStatus

router = APIRouter(tags=["Health"])


@router.get("/health", response_model=HealthCheck)
async def health_check() -> HealthCheck:
    return HealthCheck(status=HealthStatus.HEALTHY)
