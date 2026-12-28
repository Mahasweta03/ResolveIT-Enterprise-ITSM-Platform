using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/ai")]
[Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
[AiFeature("AI service status", "AI")]
public sealed class AiController(IAiServiceClient ai) : ControllerBase
{
    /// <summary>Reports whether the AI service is reachable. An outage is a normal result here, not an error.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        try
        {
            var status = await ai.GetStatusAsync(cancellationToken);
            return Ok(new { available = true, failure = (string?)null, status });
        }
        catch (AiServiceException error)
        {
            return Ok(new { available = false, failure = error.Failure.ToString(), status = (AiSystemStatus?)null });
        }
    }
}
