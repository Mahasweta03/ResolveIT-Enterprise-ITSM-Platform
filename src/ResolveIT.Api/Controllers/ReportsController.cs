using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using System.Security.Claims;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(IReportsService reportsService) : ControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ReportsSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ReportsSummaryResponse>> Summary(
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var end = toUtc?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
        var start = fromUtc?.ToUniversalTime() ?? end.AddDays(-30);
        if (start > end)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid report date range",
                Detail = "The start date must be on or before the end date."
            });

        return Ok(await reportsService.GetSummaryAsync(start, end, User, cancellationToken));
    }
}
