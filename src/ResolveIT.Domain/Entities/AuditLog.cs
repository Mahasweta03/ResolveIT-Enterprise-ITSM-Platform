using ResolveIT.Domain.Common;

namespace ResolveIT.Domain.Entities;

public sealed class AuditLog : BaseEntity
{
    public string? ActorUserId { get; set; }
    public ApplicationUser? Actor { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string? Details { get; set; }
    /// <summary>Result of the access check. Only set for requests to AI features.</summary>
    public string? Outcome { get; set; }
    /// <summary>The trace ID of the request. The logs of the API and of the AI service contain the same ID.</summary>
    public string? CorrelationId { get; set; }
}
