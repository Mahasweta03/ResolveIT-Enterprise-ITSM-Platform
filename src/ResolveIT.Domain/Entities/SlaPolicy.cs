using ResolveIT.Domain.Common;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

public class SlaPolicy : BaseEntity
{
    public IncidentPriority Priority { get; set; }
    public string Name { get; set; } = string.Empty;
    public int ResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<IncidentSla> IncidentSlas { get; set; } = new List<IncidentSla>();
}
