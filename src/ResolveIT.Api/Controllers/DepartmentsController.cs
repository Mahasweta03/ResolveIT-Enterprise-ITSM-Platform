using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/departments")]
[Authorize]
public sealed class DepartmentsController(ResolveItDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await db.Departments.AsNoTracking().OrderBy(department => department.Name)
            .Select(department => new { department.Id, department.Name, department.IsActive })
            .ToListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(DepartmentWriteRequest request, CancellationToken cancellationToken)
    {
        var department = new Department { Name = request.Name.Trim(), IsActive = request.IsActive };
        db.Departments.Add(department);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A department with that name already exists." }); }
        return Created($"/api/departments/{department.Id}", new { department.Id, department.Name, department.IsActive });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(Guid id, DepartmentWriteRequest request, CancellationToken cancellationToken)
    {
        var department = await db.Departments.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (department is null) return NotFound();
        department.Name = request.Name.Trim();
        department.IsActive = request.IsActive;
        department.UpdatedAtUtc = DateTime.UtcNow;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A department with that name already exists." }); }
        return Ok(new { department.Id, department.Name, department.IsActive });
    }
}
