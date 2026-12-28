using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;

namespace ResolveIT.Api.Controllers;

/// <summary>Shows administrators which incidents and problems are indexed, and retries those that failed.</summary>
[ApiController]
[Route("api/ai/index")]
[Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
[AiFeature("AI index", "AI")]
public sealed class AiIndexController(ResolveItDbContext db, IAuditLogService audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AiIndexStatus>> Get(CancellationToken cancellationToken)
    {
        var eligible = await db.Incidents.CountAsync(AiRecordRules.UsableIncident, cancellationToken) +
            await db.ProblemRecords.CountAsync(AiRecordRules.UsableProblem, cancellationToken);
        var indexed = await db.AIIndexedRecords.CountAsync(record => record.EmbeddingModel != null, cancellationToken);
        var failed = await db.AIIndexedRecords.AsNoTracking()
            .Where(record => record.EmbeddingModel == null && record.FailedAttempts >= RecordIndexer.MaxFailedAttempts)
            .OrderBy(record => record.SourceId).Take(100)
            .Select(record => new AiIndexFailure(record.SourceId, record.SourceType.ToString(), record.LastError)).ToListAsync(cancellationToken);
        return Ok(new AiIndexStatus(eligible, indexed, failed));
    }

    [HttpPost("retry")]
    public async Task<IActionResult> Retry(CancellationToken cancellationToken)
    {
        var failed = await db.AIIndexedRecords.Where(record => record.EmbeddingModel == null && record.FailedAttempts > 0).ToListAsync(cancellationToken);
        foreach (var record in failed) record.FailedAttempts = 0;
        audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "AI indexing retried", "AiIndex", "all", $"Records: {failed.Count}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { queued = failed.Count });
    }
}
