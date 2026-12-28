"""Calls the language model and returns its answer as a validated object."""

import json
from typing import TypeVar

import openai
import structlog
from pydantic import BaseModel, ValidationError

from app.config import Settings
from app.services.errors import DependencyError
from app.services.openai_errors import translate_openai_error
from app.utils import usage

logger = structlog.stdlib.get_logger("app.language_model")
Output = TypeVar("Output", bound=BaseModel)


GROQ_URL = "https://api.groq.com/openai/v1"
# Groq's free plan allows 8,000 tokens a minute, and refuses a single request that needs more.
_GROQ_SOURCE_CHARACTERS, _GROQ_OUTPUT_TOKENS = 8_000, 3_500
# Now and then a model's answer does not have the required form. The next attempt usually does.
_ATTEMPTS = 3


class _WrongForm(Exception):
    pass


class LanguageModel:
    def __init__(self, settings: Settings, client: openai.AsyncOpenAI | None = None):
        self.model = settings.llm_model
        self._effort = settings.llm_reasoning_effort
        groq = settings.llm_provider == "groq"
        self._provider = "Groq" if groq else "OpenAI"
        self._max_tokens = _GROQ_OUTPUT_TOKENS if groq else None
        # The most source text one request should hold. None: no limit.
        self.source_characters = _GROQ_SOURCE_CHARACTERS if groq else None
        secret = settings.llm_api_key if groq else settings.openai_api_key
        key = secret.get_secret_value() if secret else ""
        # The SDK waits as long as the provider asks before it tries again. On Groq's free plan that is common.
        options = {"base_url": GROQ_URL, "max_retries": 3} if groq else {"max_retries": 1}
        self._client = client or (openai.AsyncOpenAI(api_key=key, timeout=settings.llm_timeout_seconds, **options) if key else None)

    @property
    def configured(self) -> bool:
        return self._client is not None

    async def parse(self, task: str, instructions: str, data: dict, output: type[Output],
                    max_tokens: int = 4000) -> Output | None:
        """Returns None when the model refuses. The data is sent as JSON, so its text cannot end the block it is in."""
        for attempt in range(1, _ATTEMPTS + 1):
            try:
                return await self._parse_once(task, instructions, data, output, max_tokens)
            except _WrongForm as error:
                logger.warning("language_model_wrong_form", task=task, attempt=attempt)
                if attempt == _ATTEMPTS:
                    raise DependencyError("The language model returned an unusable answer.") from error

    async def _parse_once(self, task: str, instructions: str, data: dict, output: type[Output], max_tokens: int) -> Output | None:
        if self._client is None:
            raise DependencyError(f"The {self._provider} API key is not configured.")
        max_tokens = min(max_tokens, self._max_tokens or max_tokens)
        options = {"reasoning_effort": self._effort} if self._effort else {}
        try:
            usage.add(language_model_calls=1)
            async with usage.timed("language_model_ms"):
                response = await self._client.chat.completions.parse(
                    model=self.model, response_format=output, max_completion_tokens=max_tokens,
                    messages=[{"role": "system", "content": instructions},
                              {"role": "user", "content": json.dumps(data, ensure_ascii=False)}], **options)
        except ValidationError as error:
            raise _WrongForm from error
        except (openai.LengthFinishReasonError, openai.ContentFilterFinishReasonError) as error:
            logger.warning("language_model_unusable_output", task=task, error_type=type(error).__name__)
            raise DependencyError("The language model returned an unusable answer.") from error
        except openai.OpenAIError as error:
            if getattr(error, "code", None) == "json_validate_failed":  # Groq checks the form itself.
                raise _WrongForm from error
            logger.warning("language_model_failed", task=task, error_type=type(error).__name__,
                           status_code=getattr(error, "status_code", None), code=getattr(error, "code", None))
            raise translate_openai_error(error, self.model, self._provider) from error
        if response.usage:
            usage.add(input_tokens=response.usage.prompt_tokens, output_tokens=response.usage.completion_tokens)
            logger.info("language_model_called", task=task, model=self.model,
                        input_tokens=response.usage.prompt_tokens, output_tokens=response.usage.completion_tokens)
        return response.choices[0].message.parsed

    async def close(self) -> None:
        if self._client is not None:
            await self._client.close()
