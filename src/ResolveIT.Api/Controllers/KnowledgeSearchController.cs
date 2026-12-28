using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/knowledge/search")]
[Authorize]
[EnableRateLimiting(AiRateLimit.Policy)]
[AiFeature("Knowledge search", "AI")]
public sealed class KnowledgeSearchController(AiAuthorizationService authorization, AiRetrievalService retrieval, RedactionService redaction) : ControllerBase
{
    /// <summary>Returns the approved text sections closest in meaning to the query that the user may read.</summary>
    [HttpPost]
    public async Task<ActionResult<IReadOnlyList<KnowledgeSearchResult>>> Search(KnowledgeSearchRequest request,
        CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access is null) return Forbid();
        // The search text can go to an outside provider too.
        var query = (await redaction.GetRedactorAsync(cancellationToken)).Redact(request.Query.Trim());
        if (!query.IsTrusted)
            return UnprocessableEntity(new { message = "Your search may contain sensitive data, so it was not sent. Remove any passwords or keys and try again." });
        try
        {
            var found = await retrieval.RetrieveAsync(User, access, query.Text, request.Limit,
                includeTickets: false, includeWorkNotes: false, cancellationToken);
            return Ok(found.Evidence.Select(item => new KnowledgeSearchResult(item.SourceId, item.Title, item.ChunkId!.Value, item.PageNumber,
                item.Text, item.Score)).ToList());
        }
        catch (AiServiceException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Knowledge search is not available right now." });
        }
    }
}
