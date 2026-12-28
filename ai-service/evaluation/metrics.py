"""Metrics that follow from known expected results. No model is involved, so the same input always gives the same score."""

from collections.abc import Iterable, Sequence


def unique(items: Iterable[str]) -> list[str]:
    """Several chunks of one document count as one result, at the best position."""
    return list(dict.fromkeys(items))


def precision_at_k(ranked: Sequence[str], relevant: set[str], k: int) -> float:
    """Share of the first k places with a relevant document. Empty places count as wrong."""
    return sum(item in relevant for item in ranked[:k]) / k


def recall_at_k(ranked: Sequence[str], relevant: set[str], k: int) -> float:
    return sum(item in relevant for item in ranked[:k]) / len(relevant)


def reciprocal_rank(ranked: Sequence[str], relevant: set[str]) -> float:
    return next((1 / place for place, item in enumerate(ranked, 1) if item in relevant), 0.0)


def best_precision_at_k(relevant: set[str], k: int) -> float:
    """What a perfect search would reach. With one relevant document, precision@5 cannot exceed 0.2."""
    return min(len(relevant), k) / k


def fact_coverage(answer: str, facts: Sequence[Sequence[str]]) -> float:
    """Each fact is a list of accepted spellings. One of them must be in the answer."""
    text = " ".join(answer.casefold().split())
    return sum(any(spelling.casefold() in text for spelling in fact) for fact in facts) / len(facts)


def mean(values: Iterable[float]) -> float | None:
    """None means that nothing was measured. That is not the same as 0."""
    values = list(values)
    return sum(values) / len(values) if values else None
