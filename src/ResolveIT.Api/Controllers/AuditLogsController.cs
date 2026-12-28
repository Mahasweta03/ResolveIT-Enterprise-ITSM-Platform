using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/audit-logs")]
[Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
public sealed class AuditLogsController(ResolveItDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null, [FromQuery] string? entityType = null,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.AuditLogs.AsNoTracking().Include(log => log.Actor).AsQueryable();
        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(log => log.EntityType == entityType.Trim());
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(log => log.Action.Contains(term) ||
                log.EntityType.Contains(term) || log.EntityId.Contains(term) ||
                (log.Details != null && log.Details.Contains(term)) || log.CorrelationId == term || log.Outcome == term ||
                (log.Actor != null && (log.Actor.DisplayName!.Contains(term) ||
                    (log.Actor.Email != null && log.Actor.Email.Contains(term)))));
        }

        var total = await query.CountAsync(cancellationToken);
        var totalPages = (int)Math.Ceiling(total / (double)pageSize);
        page = Math.Min(page, Math.Max(totalPages, 1));
        var items = await query.OrderByDescending(log => log.CreatedAtUtc).ThenByDescending(log => log.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(log => new
            {
                log.Id,
                log.ActorUserId,
                actorDisplayName = log.Actor == null ? null : log.Actor.DisplayName,
                log.Action,
                log.EntityType,
                log.EntityId,
                log.Details,
                log.Outcome,
                log.CorrelationId,
                log.CreatedAtUtc
            }).ToListAsync(cancellationToken);
        return Ok(new { items, page, pageSize, total, totalPages });
    }
}
