namespace ResolveIT.Application.Services;

public interface IAuditLogService
{
    void Record(string? actorUserId, string action, string entityType, string entityId,
        string? details, DateTime occurredAtUtc, string? outcome = null);
}
