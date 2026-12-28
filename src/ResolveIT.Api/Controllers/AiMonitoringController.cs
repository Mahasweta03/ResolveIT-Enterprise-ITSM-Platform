using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResolveIT.Api.Services;
using ResolveIT.Application;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/ai/monitoring")]
[Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
[AiFeature("AI monitoring", "AI")]
public sealed class AiMonitoringController(AiMonitoringService monitoring) : ControllerBase
{
    /// <summary>Usage, speed, token counts, failures and feedback of the last days.</summary>
    [HttpGet]
    public async Task<ActionResult<AiMonitoringResponse>> Get([FromQuery, Range(1, 365)] int days = 30, CancellationToken cancellationToken = default) =>
        Ok(await monitoring.GetAsync(days, cancellationToken));
}
