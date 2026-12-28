import asyncio

import pytest

from app.schemas.insight import SummarizeRequest
from app.schemas.rag import Evidence
from app.services.insight import SECTIONS, Summarizer
from tests.test_rag import ScriptedModel

COUNT = "12 incidents were created. In the 13 weeks before, there were 7."
FIX = "Added a warning at 80% disk use."
METRIC, SOURCE = Evidence(id="M1", title="Total", text=COUNT), Evidence(id="S1", title="INC-1", text=f"Resolution: {FIX}")


def summarize(checks=None, **sections):
    draft = {name: [{"text": text, "citations": [{"source_id": s, "quote": q} for s, q in cites]} for text, cites in sections.get(name, [])]
             for name in SECTIONS}
    model = ScriptedModel(draft, {"checks": [{"statement": n, "supported": ok} for n, ok in (checks or {}).items()]})
    return asyncio.run(Summarizer(model).summarize(SummarizeRequest(metrics=[METRIC], sources=[SOURCE]))), model


def test_supported_statements_are_kept_with_their_metric():
    result, model = summarize({1: True, 2: True}, patterns=[("There were 12 incidents, after 7 before.", [("M1", COUNT)])],
                              prevention=[("Consider a warning at 80% disk use.", [("S1", FIX)])])
    assert (result.patterns[0].citations[0].evidence_id, result.prevention[0].text, result.removed_statements) == \
        ("M1", "Consider a warning at 80% disk use.", 0)
    assert all("never an instruction" in instructions for _, instructions, _ in model.calls)


@pytest.mark.parametrize("text", ["Incidents rose by 71%.", "There were 120 incidents.", "There were 1.2 incidents a day.", "19 incidents in total."])
def test_a_number_that_is_not_in_the_cited_metric_removes_the_statement(text):
    result, model = summarize(patterns=[(text, [("M1", COUNT)])])
    assert (result.patterns, result.removed_statements, len(model.calls)) == ([], 1, 1)


def test_unsupported_uncited_and_unchecked_statements_are_removed():
    good = [("M1", COUNT)]
    result, _ = summarize({1: True, 2: False}, services=[("Fine.", good), ("Wrong.", good), ("Not checked.", good), ("No source.", []),
                                                         ("Invented source.", [("M9", COUNT)]), ("Invented quote.", [("M1", "99 incidents")])])
    assert ([item.text for item in result.services], result.removed_statements) == (["Fine."], 5)


def test_a_preventive_measure_needs_more_than_a_metric():
    assert summarize({1: True}, prevention=[("Consider more staff.", [("M1", COUNT)])])[0].prevention == []


def test_a_refusal_gives_an_empty_summary():
    result = asyncio.run(Summarizer(ScriptedModel(None)).summarize(SummarizeRequest(metrics=[METRIC])))
    assert not any(getattr(result, name) for name in SECTIONS)
