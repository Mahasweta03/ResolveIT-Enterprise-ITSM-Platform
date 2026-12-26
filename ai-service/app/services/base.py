"""
ResolveIT AI Service — Base service.

Infrastructure base class for AI service business logic. Concrete services
(incident analysis, etc.) will derive from this.
"""


class BaseAIService:
    """Base service for AI-related business logic."""

    def __init__(self, service_name: str = "AI"):
        self.service_name = service_name
