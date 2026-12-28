using System.Diagnostics;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Services;

public sealed class AuditLogService(ResolveItDbContext db) : IAuditLogService
{
    public void Record(string? actorUserId, string action, string entityType, string entityId,
        string? details, DateTime occurredAtUtc, string? outcome = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details?.Length > 2000 ? details[..2000] : details,
            Outcome = outcome,
            CorrelationId = Activity.Current?.TraceId.ToString(),
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc
        });
    }
}
