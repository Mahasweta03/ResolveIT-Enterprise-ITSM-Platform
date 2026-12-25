using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Api.Services;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/teams")]
[Authorize(Roles = ApplicationRoles.AdminOrManager + "," + ApplicationRoles.SupportEngineer)]
public sealed class TeamsController(ResolveItDbContext db, UserManager<ApplicationUser> users, IncidentAccessService access,
    IAuditLogService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var teams = access.ApplyTeamReadScope(User, db.Teams.AsNoTracking());
        return Ok(await teams.OrderBy(team => team.Name)
            .Select(team => new { team.Id, team.Name, team.Description, team.TeamLeadUserId, team.IsActive, team.CreatedAtUtc })
            .ToListAsync(cancellationToken));
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(TeamWriteRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateTeamLeadAsync(request.TeamLeadUserId, cancellationToken) is { } error) return error;
        var team = new Team { Name = request.Name.Trim(), Description = request.Description?.Trim(), TeamLeadUserId = request.TeamLeadUserId };
        db.Teams.Add(team);
        audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Team created", "Team", team.Id.ToString(),
            $"Name: {team.Name}; manager: {team.TeamLeadUserId ?? "none"}", team.CreatedAtUtc);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A team with that name already exists." }); }
        return CreatedAtAction(nameof(GetById), new { id = team.Id }, new { team.Id, team.Name, team.Description, team.TeamLeadUserId, team.IsActive, team.CreatedAtUtc });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var team = await db.Teams.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (team is not null && !await access.CanAccessTeamAsync(User, id, cancellationToken)) return Forbid();
        return team is null ? NotFound() : Ok(new { team.Id, team.Name, team.Description, team.TeamLeadUserId, team.IsActive, team.CreatedAtUtc });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(Guid id, TeamWriteRequest request, CancellationToken cancellationToken)
    {
        var team = await db.Teams.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (team is null) return NotFound();
        if (await ValidateTeamLeadAsync(request.TeamLeadUserId, cancellationToken) is { } error) return error;
        var oldName = team.Name;
        var oldLeadUserId = team.TeamLeadUserId;
        var oldActive = team.IsActive;
        team.Name = request.Name.Trim();
        team.Description = request.Description?.Trim();
        team.TeamLeadUserId = request.TeamLeadUserId;
        team.IsActive = request.IsActive;
        team.UpdatedAtUtc = DateTime.UtcNow;
        if (oldName != team.Name || oldLeadUserId != team.TeamLeadUserId || oldActive != team.IsActive)
            audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Team updated", "Team", team.Id.ToString(),
                $"Name: {oldName} -> {team.Name}; manager: {oldLeadUserId ?? "none"} -> {team.TeamLeadUserId ?? "none"}; active: {oldActive} -> {team.IsActive}",
                team.UpdatedAtUtc);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "A team with that name already exists." }); }
        return Ok(new { team.Id, team.Name, team.Description, team.TeamLeadUserId, team.IsActive, team.CreatedAtUtc });
    }

    [HttpGet("{id:guid}/members")]
    public async Task<IActionResult> Members(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Teams.AnyAsync(team => team.Id == id, cancellationToken)) return NotFound();
        if (!await access.CanAccessTeamAsync(User, id, cancellationToken)) return Forbid();
        var members = await db.TeamMembers.AsNoTracking().Where(member => member.TeamId == id)
            .Select(member => new { member.User.Id, member.User.DisplayName, member.User.Email, member.User.IsActive, member.JoinedAtUtc }).ToListAsync(cancellationToken);
        var legacyMembers = await db.Users.AsNoTracking().Where(user => user.TeamId == id &&
                !db.TeamMembers.Any(member => member.TeamId == id && member.UserId == user.Id))
            .Select(user => new { user.Id, user.DisplayName, user.Email, user.IsActive, JoinedAtUtc = (DateTime?)null }).ToListAsync(cancellationToken);
        return Ok(members.Cast<object>().Concat(legacyMembers).ToList());
    }

    [HttpPost("{id:guid}/members")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> AddMember(Guid id, TeamMemberRequest request, CancellationToken cancellationToken)
    {
        var team = await db.Teams.FirstOrDefaultAsync(item => item.Id == id && item.IsActive, cancellationToken);
        var user = await users.FindByIdAsync(request.UserId);
        if (team is null || user is null || !user.IsActive || !await users.IsInRoleAsync(user, ApplicationRoles.SupportEngineer)) return NotFound();
        if (await db.TeamMembers.AnyAsync(member => member.TeamId == id && member.UserId == user.Id, cancellationToken))
            return Conflict(new { message = "The user is already a member of this team." });
        db.TeamMembers.Add(new TeamMember { TeamId = id, UserId = user.Id, JoinedAtUtc = DateTime.UtcNow });
        if (user.TeamId is null) user.TeamId = id;
        audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Team member added", "Team", id.ToString(),
            $"User: {user.Id}", DateTime.UtcNow);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return Conflict(new { message = "The user is already a member of this team." }); }
        return Ok(new { teamId = id, userId = user.Id });
    }

    [HttpDelete("{id:guid}/members/{userId}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> RemoveMember(Guid id, string userId, CancellationToken cancellationToken)
    {
        var member = await db.TeamMembers.FirstOrDefaultAsync(item => item.TeamId == id && item.UserId == userId, cancellationToken);
        var user = await db.Users.FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (member is null && user?.TeamId != id) return NotFound();
        if (member is not null) db.TeamMembers.Remove(member);
        if (user?.TeamId == id)
            user.TeamId = await db.TeamMembers.Where(item => item.UserId == userId && item.TeamId != id)
                .Select(item => (Guid?)item.TeamId).FirstOrDefaultAsync(cancellationToken);
        audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Team member removed", "Team", id.ToString(),
            $"User: {userId}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<IActionResult?> ValidateTeamLeadAsync(string? userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        var selectedUser = await users.FindByIdAsync(userId);
        var validLead = selectedUser is { IsActive: true } &&
            await users.IsInRoleAsync(selectedUser, ApplicationRoles.IncidentManager);
        return validLead ? null : BadRequest(new { message = "The selected team lead must be an active Manager." });
    }

}
