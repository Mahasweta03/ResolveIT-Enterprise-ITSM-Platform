using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/incidents/{id:guid}/similar")]
[Authorize(Roles = ApplicationRoles.Internal)]
[EnableRateLimiting(AiRateLimit.Policy)]
[AiFeature("Similar incidents", "Incident")]
public sealed class SimilarIncidentsController(ResolveItDbContext db, IncidentAccessService incidents, AiAuthorizationService authorization,
    SimilarIncidentService similar) : ControllerBase
{
    /// <summary>Returns finished incidents like this one. Support engineers only get incidents of their own teams.</summary>
    [HttpGet]
    public async Task<ActionResult<SimilarIncidentsResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access?.Incidents is null) return Forbid();
        var incident = await db.Incidents.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        if (!await incidents.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        try { return Ok(await similar.FindAsync(User, access, incident, cancellationToken)); }
        catch (AiServiceException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Similar incidents are not available right now." });
        }
    }
}
