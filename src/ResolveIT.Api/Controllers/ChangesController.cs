using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Application;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/changes")]
[Authorize(Roles = ApplicationRoles.AdminOrManager)]
public class ChangesController : ControllerBase
{
    private readonly ResolveItDbContext _db;
    public ChangesController(ResolveItDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var changes = await _db.ChangeRequests.AsNoTracking().Include(x => x.Approvals)
            .OrderByDescending(x => x.CreatedAtUtc).ToListAsync();
        return Ok(changes.Select(ToResponse).ToList());
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Create(ChangeWriteRequest request)
    {
        if (request.PlannedStartUtc.HasValue && request.PlannedEndUtc.HasValue && request.PlannedEndUtc <= request.PlannedStartUtc)
            return BadRequest(new { message = "The planned end time must be after the planned start time." });
        var change = new ChangeRequest
        {
            Title = request.Title.Trim(), Description = request.Description.Trim(), BusinessJustification = request.BusinessJustification.Trim(),
            RiskAssessment = request.RiskAssessment.Trim(), ImpactAssessment = request.ImpactAssessment.Trim(),
            ImplementationPlan = request.ImplementationPlan.Trim(), RollbackPlan = request.RollbackPlan.Trim(),
            PlannedStartUtc = request.PlannedStartUtc, PlannedEndUtc = request.PlannedEndUtc,
            RequestedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!, Status = ChangeStatus.Submitted
        };
        _db.ChangeRequests.Add(change); await _db.SaveChangesAsync(); return Ok(ToResponse(change));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var change = await _db.ChangeRequests.AsNoTracking().Include(x => x.Approvals)
            .FirstOrDefaultAsync(x => x.Id == id);
        return change is null ? NotFound() : Ok(ToResponse(change));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Update(Guid id, ChangeWriteRequest request)
    {
        var change = await _db.ChangeRequests.FindAsync(id); if (change is null) return NotFound();
        if (change.Status is not (ChangeStatus.Draft or ChangeStatus.Submitted))
            return Conflict(new { message = "Only draft or submitted change requests can be edited." });
        if (request.PlannedStartUtc.HasValue && request.PlannedEndUtc.HasValue && request.PlannedEndUtc <= request.PlannedStartUtc)
            return BadRequest(new { message = "The planned end time must be after the planned start time." });
        change.Title = request.Title.Trim(); change.Description = request.Description.Trim(); change.BusinessJustification = request.BusinessJustification.Trim();
        change.RiskAssessment = request.RiskAssessment.Trim(); change.ImpactAssessment = request.ImpactAssessment.Trim();
        change.ImplementationPlan = request.ImplementationPlan.Trim(); change.RollbackPlan = request.RollbackPlan.Trim();
        change.PlannedStartUtc = request.PlannedStartUtc; change.PlannedEndUtc = request.PlannedEndUtc; change.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(); return Ok(ToResponse(change));
    }

    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Approve(Guid id, [FromBody] string? comments)
    {
        var change = await _db.ChangeRequests.FindAsync(id); if (change is null) return NotFound();
        if (change.Status != ChangeStatus.Submitted) return Conflict(new { message = "Only submitted change requests can be approved." });
        change.Status = ChangeStatus.Approved;
        _db.ChangeApprovals.Add(new ChangeApproval { ChangeRequestId = id, ApproverUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!, IsApproved = true, Comments = comments });
        await _db.SaveChangesAsync(); return Ok(ToResponse(change));
    }

    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Reject(Guid id, [FromBody] string? comments)
    {
        var change = await _db.ChangeRequests.FindAsync(id); if (change is null) return NotFound();
        if (change.Status != ChangeStatus.Submitted) return Conflict(new { message = "Only submitted change requests can be rejected." });
        change.Status = ChangeStatus.Rejected;
        _db.ChangeApprovals.Add(new ChangeApproval { ChangeRequestId = id, ApproverUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!, IsApproved = false, Comments = comments });
        await _db.SaveChangesAsync(); return Ok(ToResponse(change));
    }

    private static ChangeRequestResponse ToResponse(ChangeRequest change) => new(
        change.Id,
        change.Title,
        change.Description,
        change.BusinessJustification,
        change.RiskAssessment,
        change.ImpactAssessment,
        change.ImplementationPlan,
        change.RollbackPlan,
        ToUtcOffset(change.PlannedStartUtc),
        ToUtcOffset(change.PlannedEndUtc),
        change.Status,
        change.RequestedByUserId,
        ToUtcOffset(change.CreatedAtUtc),
        ToUtcOffset(change.UpdatedAtUtc),
        change.Approvals.Select(approval => new ChangeApprovalResponse(
            approval.Id,
            approval.ApproverUserId,
            approval.IsApproved,
            approval.Comments,
            ToUtcOffset(approval.CreatedAtUtc))).ToList());

    private static DateTimeOffset? ToUtcOffset(DateTime? value) =>
        value.HasValue ? ToUtcOffset(value.Value) : null;

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
