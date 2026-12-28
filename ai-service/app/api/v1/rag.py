"""Question answering endpoint."""

from fastapi import APIRouter, Request

from app.schemas.insight import SummarizeRequest, SummarizeResponse
from app.schemas.investigation import InvestigateRequest, InvestigateResponse
from app.schemas.rag import AnswerRequest, AnswerResponse, UnderstandRequest, UnderstandResponse

router = APIRouter(prefix="/rag", tags=["RAG"])


@router.post("/understand", response_model=UnderstandResponse)
async def understand(request: Request, body: UnderstandRequest) -> UnderstandResponse:
    """Turn a follow-up question into one that can be searched alone."""
    return await request.app.state.rag.understand(body)


@router.post("/answer", response_model=AnswerResponse)
async def answer(request: Request, body: AnswerRequest) -> AnswerResponse:
    """Answer from the given evidence only. The caller has already checked that the user may read it."""
    return await request.app.state.rag.answer(body)


@router.post("/investigate", response_model=InvestigateResponse)
async def investigate(request: Request, body: InvestigateRequest) -> InvestigateResponse:
    """Write an investigation report from the given text only. It suggests; it cannot change anything."""
    return await request.app.state.investigator.investigate(body)


@router.post("/summarize", response_model=SummarizeResponse)
async def summarize(request: Request, body: SummarizeRequest) -> SummarizeResponse:
    """Explain metrics that were computed elsewhere. Statements with a number that is not in a cited metric are removed."""
    return await request.app.state.summarizer.summarize(body)
