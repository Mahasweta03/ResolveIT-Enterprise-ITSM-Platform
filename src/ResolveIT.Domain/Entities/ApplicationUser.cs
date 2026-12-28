using Microsoft.AspNetCore.Identity;

namespace ResolveIT.Domain.Entities;

public class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>Assigned by the database when the account is created, for example EMP-1001. Never changes.</summary>
    public string? EmployeeId { get; set; }
    public string? Department { get; set; }
    public Guid? DepartmentId { get; set; }
    public Department? DepartmentRecord { get; set; }
    public string? JobTitle { get; set; }
    public bool MustChangePassword { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
}
