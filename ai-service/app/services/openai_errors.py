"""Turns errors of OpenAI, or of a service with the same API, into messages an administrator can act on."""

import openai

from app.services.errors import DependencyError, DocumentError

# Waiting does not help with these: someone has to add credit.
_NO_CREDIT_CODES = {"insufficient_quota", "credit_balance_exhausted"}


def translate_openai_error(error: openai.OpenAIError, model: str, provider: str = "OpenAI") -> Exception:
    if isinstance(error, (openai.AuthenticationError, openai.PermissionDeniedError)):
        return DependencyError(f"{provider} rejected the API key.")
    if isinstance(error, openai.RateLimitError):
        return DependencyError(f"The {provider} account has no remaining credit." if error.code in _NO_CREDIT_CODES
                               else f"{provider} is limiting requests. Try again later.")
    if isinstance(error, openai.NotFoundError):
        return DependencyError(f"The {provider} account cannot use the model {model}.")
    if isinstance(error, openai.APIStatusError) and error.status_code == 413:
        return DependencyError(f"The request is larger than the {provider} plan allows.")
    if isinstance(error, (openai.BadRequestError, openai.UnprocessableEntityError)):
        return DocumentError(f"{provider} could not process this text.")
    return DependencyError(f"{provider} could not be reached.")
