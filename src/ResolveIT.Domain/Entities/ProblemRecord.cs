using ResolveIT.Domain.Common;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

public class ProblemRecord : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? RootCause { get; set; }
    public string? Workaround { get; set; }
    public string? PermanentSolution { get; set; }
    public ProblemStatus Status { get; set; } = ProblemStatus.Investigating;
    public string? OwnerUserId { get; set; }
    /// <summary>Approved for AI answers. Any change to the content removes the approval.</summary>
    public bool IsApproved { get; set; }
    public ProblemSharing Sharing { get; set; } = ProblemSharing.ManagersOnly;
    public string? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public ICollection<ProblemIncidentLink> IncidentLinks { get; set; } = new List<ProblemIncidentLink>();
}

public class ProblemIncidentLink : BaseEntity
{
    public Guid ProblemRecordId { get; set; }
    public ProblemRecord ProblemRecord { get; set; } = null!;
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
}
