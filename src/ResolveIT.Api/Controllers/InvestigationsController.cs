using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

/// <summary>AI investigation of one incident, for staff who may open that incident. Reports are suggestions and change nothing.</summary>
[ApiController]
[Route("api/incidents/{id:guid}/investigations")]
[Authorize(Roles = ApplicationRoles.Internal)]
[AiFeature("AI investigation", "Incident")]
public sealed class InvestigationsController(ResolveItDbContext db, IncidentAccessService incidents, AiAuthorizationService authorization,
    InvestigationService investigations) : ControllerBase
{
    /// <summary>Returns the newest report the user may read, or 204.</summary>
    [HttpGet("latest")]
    public async Task<ActionResult<InvestigationResponse>> Latest(Guid id, CancellationToken cancellationToken)
    {
        var (access, incident, error) = await AuthorizeAsync(id, cancellationToken);
        if (error is not null) return error;
        var report = await investigations.GetAsync(User, access!, incident!, cancellationToken);
        return report is null ? NoContent() : Ok(report);
    }

    [HttpPost]
    [EnableRateLimiting(AiRateLimit.InvestigationPolicy)]
    public async Task<ActionResult<InvestigationResponse>> Create(Guid id, CancellationToken cancellationToken)
    {
        var (access, incident, error) = await AuthorizeAsync(id, cancellationToken);
        if (error is not null) return error;
        try
        {
            var report = await investigations.CreateAsync(User, access!, incident!, cancellationToken);
            return report is null
                ? UnprocessableEntity(new { message = "This incident's text could not be checked for sensitive data, so it was not sent to the AI." })
                : Ok(report);
        }
        catch (AiServiceException failure)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = failure.Failure == AiServiceFailure.TimedOut
                ? "The investigation took too long. Try again." : "The AI investigation is not available right now." });
        }
    }

    [HttpPut("{investigationId:guid}/feedback")]
    public async Task<IActionResult> Feedback(Guid id, Guid investigationId, AiFeedbackRequest request, CancellationToken cancellationToken)
    {
        var (access, incident, error) = await AuthorizeAsync(id, cancellationToken);
        if (error is not null) return error;
        return this.ToResult(await investigations.SaveFeedbackAsync(User, access!, incident!, investigationId, request, cancellationToken));
    }

    private async Task<(AiAccess?, Incident?, ActionResult?)> AuthorizeAsync(Guid id, CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access?.Incidents is null) return (null, null, Forbid());
        var incident = await db.Incidents.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return (null, null, NotFound());
        return await incidents.CanReadAsync(User, incident, cancellationToken) ? (access, incident, null) : (null, null, Forbid());
    }
}
