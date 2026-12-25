using ResolveIT.Domain.Common;

namespace ResolveIT.Domain.Entities;

public class Team : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? TeamLeadUserId { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<ApplicationUser> Members { get; set; } = new List<ApplicationUser>();
    public ICollection<TeamMember> TeamMembers { get; set; } = new List<TeamMember>();
}

public class IncidentAssignment
{
    public Guid AssignmentId { get; set; } = Guid.NewGuid();
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public string? AssignedToUserId { get; set; }
    public ApplicationUser? AssignedTo { get; set; }
    public string AssignedByUserId { get; set; } = string.Empty;
    public ApplicationUser AssignedBy { get; set; } = null!;
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
    public string? AssignmentInstructions { get; set; }
    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsCurrent { get; set; }
}

public class JobCategory
{
    public Guid JobCategoryId { get; set; } = Guid.NewGuid();
    public string CategoryName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}
