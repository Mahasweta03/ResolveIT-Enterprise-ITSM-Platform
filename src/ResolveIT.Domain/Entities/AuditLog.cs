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
}
