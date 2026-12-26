"""Environment-based settings. Every value can be overridden by an environment variable."""

from functools import lru_cache
from typing import Literal

from pydantic import Field, SecretStr
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    """Core application settings loaded from the environment, with .env as a fallback."""

    app_name: str = "ResolveIT AI Service"
    project_version: str = "0.1.0"
    api_v1_str: str = "/api/v1"
    environment: Literal["development", "testing", "production"] = "production"
    log_level: Literal["DEBUG", "INFO", "WARNING", "ERROR"] = "INFO"

    # Shared secret the ASP.NET Core API sends in the X-API-Key header.
    api_key: SecretStr = Field(..., min_length=32)

    qdrant_url: str = "http://localhost:6333"
    qdrant_api_key: SecretStr | None = None
    qdrant_timeout_seconds: float = Field(2.0, gt=0, le=30)

    # hide_input_in_errors keeps a rejected key out of startup error output.
    model_config = SettingsConfigDict(
        env_file=".env",
        env_file_encoding="utf-8",
        extra="ignore",
        hide_input_in_errors=True,
    )


@lru_cache
def get_settings() -> Settings:
    return Settings()
