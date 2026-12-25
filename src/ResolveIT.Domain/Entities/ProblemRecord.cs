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
    public ICollection<ProblemIncidentLink> IncidentLinks { get; set; } = new List<ProblemIncidentLink>();
}

public class ProblemIncidentLink : BaseEntity
{
    public Guid ProblemRecordId { get; set; }
    public ProblemRecord ProblemRecord { get; set; } = null!;
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
}
