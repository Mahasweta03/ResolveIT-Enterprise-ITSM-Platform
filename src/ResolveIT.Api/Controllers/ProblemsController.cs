using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/problems")]
[Authorize(Roles = ApplicationRoles.AdminOrManager)]
public class ProblemsController : ControllerBase
{
    private readonly ResolveItDbContext _db;
    private readonly IAuditLogService _audit;
    public ProblemsController(ResolveItDbContext db, IAuditLogService audit) { _db = db; _audit = audit; }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _db.ProblemRecords.AsNoTracking();
        var total = await query.CountAsync();
        var currentPage = Math.Max(1, page);
        var records = await query.Include(x => x.IncidentLinks).OrderByDescending(x => x.CreatedAtUtc)
            .Skip((currentPage - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new ProblemRecordListResponse(records.Select(ToResponse).ToList(), total, currentPage, pageSize));
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Create(ProblemWriteRequest request)
    {
        if (!Enum.IsDefined(request.Status)) return BadRequest(new { message = "Unknown problem status." });
        var problem = new ProblemRecord { Title = request.Title.Trim(), Description = request.Description.Trim(), RootCause = request.RootCause,
            Workaround = request.Workaround, PermanentSolution = request.PermanentSolution, Status = request.Status,
            OwnerUserId = request.OwnerUserId ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value };
        _db.ProblemRecords.Add(problem); await _db.SaveChangesAsync(); return Ok(ToResponse(problem));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) => await _db.ProblemRecords.AsNoTracking().Include(x => x.IncidentLinks)
        .FirstOrDefaultAsync(x => x.Id == id) is { } problem ? Ok(ToResponse(problem)) : NotFound();

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Update(Guid id, ProblemWriteRequest request)
    {
        var problem = await _db.ProblemRecords.FindAsync(id); if (problem is null) return NotFound();
        if (!Enum.IsDefined(request.Status)) return BadRequest(new { message = "Unknown problem status." });
        // Someone approved the earlier text, not this one.
        if (problem.IsApproved && (problem.Title != request.Title.Trim() || problem.Description != request.Description.Trim() ||
            problem.RootCause != request.RootCause || problem.Workaround != request.Workaround ||
            problem.PermanentSolution != request.PermanentSolution || !IsConcluded(request.Status)))
        {
            RemoveApproval(problem);
            _audit.Record(UserId, "Problem approval removed", "ProblemRecord", id.ToString(), "The content changed.", DateTime.UtcNow);
        }
        problem.Title = request.Title.Trim(); problem.Description = request.Description.Trim(); problem.RootCause = request.RootCause;
        problem.Workaround = request.Workaround; problem.PermanentSolution = request.PermanentSolution;
        problem.Status = request.Status; problem.OwnerUserId = request.OwnerUserId; problem.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(); return Ok(ToResponse(problem));
    }

    /// <summary>Approves a problem record for AI answers and sets who gets it, or withdraws it.</summary>
    [HttpPut("{id:guid}/sharing")]
    public async Task<IActionResult> Share(Guid id, ProblemSharingRequest request)
    {
        var problem = await _db.ProblemRecords.Include(x => x.IncidentLinks).FirstOrDefaultAsync(x => x.Id == id);
        if (problem is null) return NotFound();
        if (!Enum.IsDefined(request.Sharing)) return BadRequest(new { message = "Unknown sharing option." });
        if (request.Approved && !IsConcluded(problem.Status))
            return Conflict(new { message = "Only known errors, resolved and closed problems can be approved." });
        var now = DateTime.UtcNow;
        if (request.Approved) (problem.IsApproved, problem.ApprovedByUserId, problem.ApprovedAtUtc) = (true, UserId, now);
        else RemoveApproval(problem);
        problem.Sharing = request.Sharing;
        problem.UpdatedAtUtc = now;
        _audit.Record(UserId, request.Approved ? "Problem approved for sharing" : "Problem approval removed", "ProblemRecord",
            id.ToString(), $"Sharing: {request.Sharing}", now);
        await _db.SaveChangesAsync();
        return Ok(ToResponse(problem));
    }

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private static bool IsConcluded(ProblemStatus status) => status is ProblemStatus.KnownError or ProblemStatus.Resolved or ProblemStatus.Closed;

    private static void RemoveApproval(ProblemRecord problem) =>
        (problem.IsApproved, problem.ApprovedByUserId, problem.ApprovedAtUtc) = (false, null, null);

    private static ProblemRecordResponse ToResponse(ProblemRecord problem) => new(
        problem.Id,
        problem.Title,
        problem.Description,
        problem.RootCause,
        problem.Workaround,
        problem.PermanentSolution,
        problem.Status,
        problem.OwnerUserId,
        ToUtcOffset(problem.CreatedAtUtc),
        ToUtcOffset(problem.UpdatedAtUtc),
        problem.IncidentLinks.Select(link => new ProblemIncidentLinkResponse(link.Id, link.IncidentId)).ToList(),
        problem.IsApproved, problem.Sharing, problem.ApprovedAtUtc is null ? null : ToUtcOffset(problem.ApprovedAtUtc.Value));

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
