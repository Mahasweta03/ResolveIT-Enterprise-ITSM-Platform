using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/categories")]
[Authorize]
public sealed class CategoriesController(ResolveItDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var categories = db.IncidentCategories.AsNoTracking();
        if (!User.IsInRole(ApplicationRoles.Admin) && !User.IsInRole(ApplicationRoles.LegacyAdmin))
            categories = categories.Where(category => category.IsActive);
        return Ok(await categories
            .OrderBy(category => category.CategoryName)
            .Select(category => new { category.CategoryId, category.CategoryName, category.Description, category.IsActive })
            .ToListAsync(cancellationToken));
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(IncidentCategoryWriteRequest request, CancellationToken cancellationToken)
    {
        var category = new IncidentCategory { CategoryName = request.CategoryName.Trim(), Description = request.Description?.Trim(), IsActive = request.IsActive };
        db.IncidentCategories.Add(category);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "An incident category with that name already exists." }); }
        return Created("/api/categories", new { category.CategoryId, category.CategoryName, category.Description, category.IsActive });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(Guid id, IncidentCategoryWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await db.IncidentCategories.FirstOrDefaultAsync(item => item.CategoryId == id, cancellationToken);
        if (category is null) return NotFound();
        var oldName = category.CategoryName;
        var newName = request.CategoryName.Trim();
        if (!string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            var incidents = await db.Incidents.Where(incident => incident.CategoryId == id).ToListAsync(cancellationToken);
            foreach (var incident in incidents) incident.Category = newName;
        }
        category.CategoryName = newName;
        category.Description = request.Description?.Trim();
        category.IsActive = request.IsActive;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "An incident category with that name already exists." }); }
        return Ok(new { category.CategoryId, category.CategoryName, category.Description, category.IsActive });
    }
}
