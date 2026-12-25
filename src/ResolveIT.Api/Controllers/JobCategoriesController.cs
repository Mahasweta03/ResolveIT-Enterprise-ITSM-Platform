using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/job-categories")]
[Authorize]
public sealed class JobCategoriesController(ResolveItDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await db.JobCategories.AsNoTracking().OrderBy(category => category.CategoryName)
            .Select(category => new { category.JobCategoryId, category.CategoryName, category.Description, category.IsActive })
            .ToListAsync(cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var category = await db.JobCategories.AsNoTracking()
            .Where(item => item.JobCategoryId == id)
            .Select(item => new { item.JobCategoryId, item.CategoryName, item.Description, item.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        return category is null ? NotFound() : Ok(category);
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(JobCategoryWriteRequest request, CancellationToken cancellationToken)
    {
        var category = new JobCategory
        {
            CategoryName = request.CategoryName.Trim(),
            Description = request.Description?.Trim(),
            IsActive = request.IsActive
        };
        db.JobCategories.Add(category);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A job category with that name already exists." }); }
        return CreatedAtAction(nameof(Get), new { id = category.JobCategoryId }, new
        {
            category.JobCategoryId, category.CategoryName, category.Description, category.IsActive
        });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(Guid id, JobCategoryWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await db.JobCategories.FirstOrDefaultAsync(item => item.JobCategoryId == id, cancellationToken);
        if (category is null) return NotFound();
        category.CategoryName = request.CategoryName.Trim();
        category.Description = request.Description?.Trim();
        category.IsActive = request.IsActive;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A job category with that name already exists." }); }
        return Ok(new { category.JobCategoryId, category.CategoryName, category.Description, category.IsActive });
    }
}
