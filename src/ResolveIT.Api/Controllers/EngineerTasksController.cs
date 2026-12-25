using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/engineer/tasks")]
[Authorize(Roles = ApplicationRoles.SupportEngineer)]
public sealed class EngineerTasksController(ResolveItDbContext db, IncidentAccessService access) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var tasks = await db.EngineerTasks.AsNoTracking().Include(item => item.Incident)
            .Where(item => item.AssignedToUserId == userId)
            .OrderBy(item => item.IsCompleted).ThenBy(item => item.DueAtUtc).ThenByDescending(item => item.CreatedAtUtc)
            .Select(item => new { item.Id, item.IncidentId, item.Incident.TicketNumber, incidentTitle = item.Incident.Title,
                item.Title, item.IsCompleted, item.DueAtUtc, item.CompletedAtUtc, item.CreatedAtUtc, priority = item.Incident.Priority })
            .ToListAsync(cancellationToken);
        return Ok(tasks);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateEngineerTaskRequest request, CancellationToken cancellationToken)
    {
        var incident = await db.Incidents.FirstOrDefaultAsync(item => item.Id == request.IncidentId, cancellationToken);
        if (incident is null) return NotFound();
        if (!await access.CanWorkAsync(User, incident, cancellationToken)) return Forbid();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var task = new EngineerTask
        {
            IncidentId = incident.Id,
            AssignedToUserId = userId,
            CreatedByUserId = userId,
            Title = request.Title.Trim(),
            DueAtUtc = request.DueAtUtc
        };
        db.EngineerTasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { task.Id, task.IncidentId, incident.TicketNumber, incidentTitle = incident.Title, task.Title,
            task.IsCompleted, task.DueAtUtc, task.CompletedAtUtc, task.CreatedAtUtc, priority = incident.Priority });
    }

    [HttpPatch("{id:guid}/complete")]
    public async Task<IActionResult> SetComplete(Guid id, CompleteEngineerTaskRequest request, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var task = await db.EngineerTasks.FirstOrDefaultAsync(item => item.Id == id && item.AssignedToUserId == userId, cancellationToken);
        if (task is null) return NotFound();
        task.IsCompleted = request.IsCompleted;
        task.CompletedAtUtc = request.IsCompleted ? DateTime.UtcNow : null;
        task.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}

public sealed record CreateEngineerTaskRequest([Required] Guid IncidentId,
    [Required, StringLength(300, MinimumLength = 3)] string Title, DateTime? DueAtUtc);
public sealed record CompleteEngineerTaskRequest(bool IsCompleted);
