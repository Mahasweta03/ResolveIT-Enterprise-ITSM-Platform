"""Environment-based settings. Every value can be overridden by an environment variable."""

from functools import lru_cache
from typing import Literal

from pydantic import Field, SecretStr, model_validator
from pydantic_settings import BaseSettings, SettingsConfigDict


# Used where the setting is empty or 0.
_LLM_MODELS = {"groq": "openai/gpt-oss-120b", "openai": "gpt-6-luna"}
_EMBEDDING_MODELS = {"local": ("BAAI/bge-small-en-v1.5", 384), "openai": ("text-embedding-3-small", 1536)}


class Settings(BaseSettings):
    """Core application settings loaded from the environment, with .env as a fallback."""

    app_name: str = "ResolveIT AI Service"
    project_version: str = "0.1.0"
    api_v1_str: str = "/api/v1"
    environment: Literal["development", "testing", "production"] = "production"
    log_level: Literal["DEBUG", "INFO", "WARNING", "ERROR"] = "INFO"

    # Shared secret the ASP.NET Core API sends in the X-API-Key header.
    api_key: SecretStr = Field(..., min_length=32)

    max_document_bytes: int = Field(20 * 1024 * 1024, gt=0)

    qdrant_url: str = "http://localhost:6333"
    qdrant_api_key: SecretStr | None = None
    qdrant_timeout_seconds: float = Field(2.0, gt=0, le=30)
    # Use a different prefix for each environment that shares a Qdrant server.
    qdrant_collection_prefix: str = Field("resolveit_knowledge", pattern=r"^[A-Za-z0-9_-]+$")

    # "local" runs a small model inside this service: no key, no cost, and no text leaves it.
    embedding_provider: Literal["local", "openai"] = "local"
    embedding_model: str = ""
    embedding_dimensions: int = Field(0, ge=0, le=4096)

    # Writes the answers. Each provider has its own key, so that a key never goes to the other one.
    llm_provider: Literal["groq", "openai"] = "groq"
    llm_api_key: SecretStr | None = None  # Groq
    openai_api_key: SecretStr | None = None  # OpenAI, for answers and embeddings
    llm_model: str = ""
    # Leave empty for models without reasoning.
    llm_reasoning_effort: Literal["none", "low", "medium", "high", ""] = "low"
    llm_timeout_seconds: float = Field(60, gt=0, le=600)

    @model_validator(mode="after")
    def _use_defaults_of_the_provider(self):
        model, dimensions = _EMBEDDING_MODELS[self.embedding_provider]
        self.embedding_model = self.embedding_model or model
        self.embedding_dimensions = self.embedding_dimensions or dimensions
        self.llm_model = self.llm_model or _LLM_MODELS[self.llm_provider]
        return self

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
