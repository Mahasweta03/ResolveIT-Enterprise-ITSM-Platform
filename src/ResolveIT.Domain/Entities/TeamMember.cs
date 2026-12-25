using ResolveIT.Domain.Common;

namespace ResolveIT.Domain.Entities;

/// <summary>Associates a user with a team; a user can belong to more than one team.</summary>
public class TeamMember : BaseEntity
{
    public Guid TeamId { get; set; }
    public Team Team { get; set; } = null!;
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;
}
