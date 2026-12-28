"""Errors raised by services. Their messages are safe to show to users."""


class DocumentError(Exception):
    """The content itself cannot be processed, so trying again will not help."""


class DependencyError(Exception):
    """A model or Qdrant cannot be used right now. The same request may work later."""
