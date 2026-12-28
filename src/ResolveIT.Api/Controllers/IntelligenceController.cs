using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;

namespace ResolveIT.Api.Controllers;

/// <summary>Operational analytics for staff, limited to the incidents they may read. Employees have their own ticket dashboard instead.</summary>
[ApiController]
[Route("api/ai/intelligence")]
[Authorize(Roles = ApplicationRoles.Internal)]
[AiFeature("AI intelligence", "AI")]
public sealed class IntelligenceController(AiAuthorizationService authorization, IntelligenceService intelligence, IntelligenceSummaryService summaries) : ControllerBase
{
    /// <summary>Computed metrics. Uses no AI and costs nothing.</summary>
    [HttpGet]
    public async Task<ActionResult<IntelligenceResponse>> Get([FromQuery] IntelligenceFilter filter, CancellationToken cancellationToken)
    {
        if ((await authorization.GetAccessAsync(User, cancellationToken))?.Incidents is null) return Forbid();
        return Ok(await intelligence.GetAsync(User, filter, cancellationToken));
    }

    /// <summary>An AI explanation of the same metrics, with sources.</summary>
    [HttpPost("summary")]
    [EnableRateLimiting(AiRateLimit.InvestigationPolicy)]
    public async Task<ActionResult<IntelligenceSummary>> Summarize(IntelligenceFilter filter, CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access?.Incidents is null) return Forbid();
        try
        {
            var summary = await summaries.CreateAsync(User, access, filter, cancellationToken);
            return summary is null ? UnprocessableEntity(new { message = "There are no incidents in this period to summarize." }) : Ok(summary);
        }
        catch (AiServiceException failure)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = failure.Failure == AiServiceFailure.TimedOut
                ? "The summary took too long. Try again." : "The AI summary is not available right now. The metrics are not affected." });
        }
    }
}
