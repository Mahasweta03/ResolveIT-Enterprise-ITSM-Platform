using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore.Storage;
using ResolveIT.Domain.Entities;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Api.Services;
using System.Security.Cryptography;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Roles = ApplicationRoles.AdminOrManager)]
public class UsersController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly ResolveItDbContext _db;
    private readonly IAccountEmailSender _email;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<UsersController> _logger;
    private readonly IAuditLogService _audit;
    public UsersController(UserManager<ApplicationUser> users, ResolveItDbContext db, IAccountEmailSender email,
        IConfiguration config, IWebHostEnvironment environment, ILogger<UsersController> logger, IAuditLogService audit)
    { _users = users; _db = db; _email = email; _config = config; _environment = environment; _logger = logger; _audit = audit; }

    private string BuildAccountUrl(string path, string userId, string token)
    {
        var baseUrl = (_config["Client:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        return $"{baseUrl}{path}?userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}";
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var users = _users.Users.AsNoTracking().AsQueryable();
        if (User.IsInRole(ApplicationRoles.IncidentManager))
        {
            var managerId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (managerId is null) return Forbid();
            var teamIds = _db.Teams.Where(team => team.TeamLeadUserId == managerId).Select(team => team.Id);
            var engineerIds = from userRole in _db.UserRoles
                              join role in _db.Roles on userRole.RoleId equals role.Id
                              where role.Name == ApplicationRoles.SupportEngineer
                              select userRole.UserId;
            users = users.Where(user => user.IsActive && engineerIds.Contains(user.Id) &&
                ((user.TeamId.HasValue && teamIds.Contains(user.TeamId.Value)) ||
                 _db.TeamMembers.Any(member => member.UserId == user.Id && teamIds.Contains(member.TeamId))));
        }
        return Ok(await users.Select(user => new
        {
            user.Id, user.DisplayName, user.Email, user.EmployeeId, user.Department,
            user.DepartmentId, user.JobTitle, user.EmailConfirmed, user.IsActive, user.TeamId
        }).ToListAsync(cancellationToken));
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var role = NormalizeRole(request.Role);
        if (role is not (ApplicationRoles.Admin or ApplicationRoles.IncidentManager or ApplicationRoles.SupportEngineer or ApplicationRoles.Requester))
            return BadRequest(new { message = "Unknown application role." });
        if (role == ApplicationRoles.SupportEngineer && !request.TeamId.HasValue)
            return BadRequest(new { message = "A support engineer must be assigned to an active support team." });
        if (request.TeamId.HasValue)
        {
            if (role != ApplicationRoles.SupportEngineer)
                return BadRequest(new { message = "Only support engineers can be assigned to a support team." });
            if (!await _db.Teams.AnyAsync(team => team.Id == request.TeamId.Value && team.IsActive, cancellationToken))
                return BadRequest(new { message = "The selected team does not exist or is inactive." });
        }
        if (request.OnboardingMethod is not ("activationLink" or "temporaryPassword"))
            return BadRequest(new { message = "Choose a valid onboarding method." });
        if (request.OnboardingMethod == "activationLink" && !CanInvite) return InvitationsUnavailable();

        var email = request.Email.Trim().ToLowerInvariant();
        if (await _users.FindByEmailAsync(email) is not null)
            return Conflict(new { message = "An account with that email already exists." });

        var temporaryPassword = request.OnboardingMethod == "temporaryPassword" ? CreateTemporaryPassword() : null;
        var department = await GetOrCreateDepartmentAsync(request.Department, cancellationToken);
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            Department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim(),
            DepartmentId = department?.Id,
            DepartmentRecord = department,
            JobTitle = string.IsNullOrWhiteSpace(request.JobTitle) ? null : request.JobTitle.Trim(),
            MustChangePassword = temporaryPassword is not null,
            EmailConfirmed = temporaryPassword is not null,
            IsActive = request.ActivateImmediately,
            TeamId = request.TeamId,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        IDbContextTransaction? transaction = null;
        if (_db.Database.IsRelational()) transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var created = temporaryPassword is null
                ? await _users.CreateAsync(user)
                : await _users.CreateAsync(user, temporaryPassword);
            if (!created.Succeeded)
                return BadRequest(new { message = "The account could not be created.", errors = created.Errors.Select(error => error.Description) });

            var roleResult = await _users.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
                return BadRequest(new { message = "The account role could not be assigned.", errors = roleResult.Errors.Select(error => error.Description) });

            if (request.TeamId.HasValue)
                _db.TeamMembers.Add(new TeamMember { TeamId = request.TeamId.Value, UserId = user.Id, JoinedAtUtc = DateTime.UtcNow });
            _audit.Record(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                "User created", "User", user.Id,
                $"Role: {role}; active: {user.IsActive}; team: {user.TeamId?.ToString() ?? "none"}",
                user.CreatedAtUtc);
            await _db.SaveChangesAsync(cancellationToken);

            var setupUrl = temporaryPassword is null ? await SendInvitationAsync(user, cancellationToken) : null;

            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return CreatedAtAction(nameof(Get), new { id = user.Id }, new
            {
                user.Id, user.DisplayName, user.Email, user.EmployeeId, user.Department, user.DepartmentId, role, user.TeamId,
                user.JobTitle, user.IsActive,
                invitationSent = setupUrl is not null && _email.IsConfigured,
                setupUrl = _environment.IsDevelopment() ? setupUrl : null,
                temporaryPassword
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            _logger.LogError(error, "Account provisioning failed for {Email}", request.Email);
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = "The invitation could not be delivered. No account changes were committed." });
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    /// <summary>Sends a new link to someone who has not set a password yet. Earlier links stop working.</summary>
    [HttpPost("{id}/invitation")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> ResendInvitation(string id, CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.EmailConfirmed || await _users.HasPasswordAsync(user))
            return Conflict(new { message = "This account is already set up. The user can reset a forgotten password on the sign-in page." });
        if (!CanInvite) return InvitationsUnavailable();

        // If the email cannot be sent, the earlier link keeps working.
        await using var transaction = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var stamp = await _users.UpdateSecurityStampAsync(user);
            if (!stamp.Succeeded) return Conflict(new { message = "This account was changed at the same time. Try again." });
            _audit.Record(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                "Invitation sent again", "User", user.Id, null, DateTime.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);
            var setupUrl = await SendInvitationAsync(user, cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return Ok(new { user.Id, user.DisplayName, invitationSent = _email.IsConfigured, setupUrl = _environment.IsDevelopment() ? setupUrl : null });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogError(error, "Sending the invitation again failed for user {UserId}", user.Id);
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "The invitation could not be delivered. Try again later." });
        }
    }

    // Without email, the link is only shown to the administrator on a development computer.
    private bool CanInvite => _email.IsConfigured || _environment.IsDevelopment() || _environment.IsEnvironment("Testing");

    private ObjectResult InvitationsUnavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable,
        new { message = "Account invitations require configured SMTP email delivery." });

    private async Task<string> SendInvitationAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await _users.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, "ResolveIT.AccountSetup");
        var setupUrl = BuildAccountUrl("/account/setup-password", user.Id, token);
        if (_email.IsConfigured)
            await _email.SendAsync(user.Email!, "Your ResolveIT invitation",
                $"Hello {user.DisplayName},\n\nAn administrator created your ResolveIT account. Set your password using this one-time link:\n\n{setupUrl}\n\nThe link expires in two hours.", cancellationToken);
        return setupUrl;
    }

    private static string CreateTemporaryPassword()
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789!@#$%";
        return "R!7a" + string.Concat(Enumerable.Range(0, 16)
            .Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(id); if (user is null) return NotFound();
        if (User.IsInRole(ApplicationRoles.IncidentManager))
        {
            var managerId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var canView = managerId is not null && await _db.Teams.AnyAsync(team =>
                team.TeamLeadUserId == managerId &&
                ((user.TeamId.HasValue && team.Id == user.TeamId) ||
                 _db.TeamMembers.Any(member => member.UserId == user.Id && member.TeamId == team.Id)), cancellationToken);
            if (!canView) return Forbid();
        }
        var roles = await _users.GetRolesAsync(user);
        return Ok(new { user.Id, user.DisplayName, user.Email, user.IsActive, user.TeamId, user.Department, user.DepartmentId, user.JobTitle, roles });
    }

    [HttpPut("{id}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(string id, UserUpdateRequest request)
    {
        var user = await _users.FindByIdAsync(id); if (user is null) return NotFound();
        var previousRoles = await _users.GetRolesAsync(user);
        var previousRole = previousRoles.FirstOrDefault();
        var previousTeamId = user.TeamId;
        var previousActive = user.IsActive;
        if (!string.IsNullOrWhiteSpace(request.Role))
        {
            var requestedRole = NormalizeRole(request.Role);
            if (requestedRole is not (ApplicationRoles.Admin or ApplicationRoles.IncidentManager or ApplicationRoles.SupportEngineer or ApplicationRoles.Requester))
                return BadRequest(new { message = "Unknown application role." });

            var currentRoles = await _users.GetRolesAsync(user);
            if (!currentRoles.Contains(requestedRole))
            {
                if (user.Id == User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value && requestedRole != ApplicationRoles.Admin)
                    return Conflict(new { message = "An administrator cannot remove their own administrator role." });
                if (currentRoles.Contains(ApplicationRoles.Admin) && requestedRole != ApplicationRoles.Admin)
                {
                    var adminCount = (await _users.GetUsersInRoleAsync(ApplicationRoles.Admin)).Count;
                    if (adminCount <= 1) return Conflict(new { message = "At least one administrator account must remain." });
                }
                var remove = await _users.RemoveFromRolesAsync(user, currentRoles);
                if (!remove.Succeeded) return BadRequest(remove.Errors.Select(error => error.Description));
                var add = await _users.AddToRoleAsync(user, requestedRole);
                if (!add.Succeeded) return BadRequest(add.Errors.Select(error => error.Description));
                await _users.UpdateSecurityStampAsync(user);
            }
        }

        var effectiveRole = (await _users.GetRolesAsync(user)).FirstOrDefault();
        if (request.TeamId.HasValue && !await _db.Teams.AnyAsync(team => team.Id == request.TeamId.Value && team.IsActive))
            return BadRequest(new { message = "The selected team does not exist or is inactive." });
        if (request.TeamId.HasValue && effectiveRole != ApplicationRoles.SupportEngineer)
            return BadRequest(new { message = "Only support engineers can be assigned to a support team." });
        if (effectiveRole == ApplicationRoles.SupportEngineer && (!request.TeamId.HasValue || !request.IsActive))
            return BadRequest(new { message = "An active support engineer must be assigned to an active support team." });
        if (request.TeamId.HasValue && !request.IsActive)
            return BadRequest(new { message = "Inactive users cannot receive new team assignments." });
        if (await PreventLastAdminDeactivationAsync(user, request.IsActive))
            return Conflict(new { message = "An administrator cannot deactivate their own account or the last administrator account." });
        var department = await GetOrCreateDepartmentAsync(request.Department, HttpContext.RequestAborted);
        user.DisplayName = request.DisplayName.Trim(); user.IsActive = request.IsActive; user.TeamId = request.TeamId;
        user.Department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim();
        user.DepartmentId = department?.Id;
        user.DepartmentRecord = department;
        user.JobTitle = string.IsNullOrWhiteSpace(request.JobTitle) ? null : request.JobTitle.Trim();
        if (await _users.IsInRoleAsync(user, ApplicationRoles.SupportEngineer))
        {
            if (request.TeamId is { } teamId && !await _db.TeamMembers.AnyAsync(member => member.TeamId == teamId && member.UserId == user.Id))
                _db.TeamMembers.Add(new TeamMember { TeamId = teamId, UserId = user.Id, JoinedAtUtc = DateTime.UtcNow });
            if (request.TeamId is null)
                _db.TeamMembers.RemoveRange(await _db.TeamMembers.Where(member => member.UserId == user.Id).ToListAsync());
        }
        user.UpdatedAtUtc = DateTime.UtcNow;
        var result = await _users.UpdateAsync(user);
        if (result.Succeeded)
        {
            await _users.UpdateSecurityStampAsync(user);
            var actorUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (previousRole != effectiveRole)
                _audit.Record(actorUserId, "Role changed", "User", user.Id,
                    $"From: {previousRole ?? "none"}; to: {effectiveRole ?? "none"}", user.UpdatedAtUtc);
            if (previousTeamId != user.TeamId)
                _audit.Record(actorUserId, "Team assignment changed", "User", user.Id,
                    $"From: {previousTeamId?.ToString() ?? "none"}; to: {user.TeamId?.ToString() ?? "none"}", user.UpdatedAtUtc);
            if (previousActive != user.IsActive)
                _audit.Record(actorUserId, user.IsActive ? "User reactivated" : "User deactivated",
                    "User", user.Id, null, user.UpdatedAtUtc);
            await _db.SaveChangesAsync();
        }
        return result.Succeeded
            ? Ok(new { user.Id, user.DisplayName, user.Email, user.IsActive, user.TeamId })
            : BadRequest(result.Errors.Select(error => error.Description));
    }

    [HttpPatch("{id}/status")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Status(string id, [FromBody] bool isActive)
    {
        var user = await _users.FindByIdAsync(id); if (user is null) return NotFound();
        var previousActive = user.IsActive;
        if (await PreventLastAdminDeactivationAsync(user, isActive))
            return Conflict(new { message = "An administrator cannot deactivate their own account or the last administrator account." });
        user.IsActive = isActive;
        user.UpdatedAtUtc = DateTime.UtcNow;
        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded) return BadRequest(result.Errors.Select(error => error.Description));
        await _users.UpdateSecurityStampAsync(user);
        if (previousActive != user.IsActive)
        {
            _audit.Record(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                user.IsActive ? "User reactivated" : "User deactivated", "User", user.Id, null, user.UpdatedAtUtc);
            await _db.SaveChangesAsync();
        }
        return Ok(new { user.Id, user.IsActive, user.UpdatedAtUtc });
    }

    [HttpPatch("{id}/role")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Role(string id, [FromBody] string role)
    {
        var user = await _users.FindByIdAsync(id); if (user is null) return NotFound();
        role = NormalizeRole(role);
        if (role is not (ApplicationRoles.Admin or ApplicationRoles.IncidentManager or ApplicationRoles.SupportEngineer or ApplicationRoles.Requester))
            return BadRequest(new { message = "Unknown application role." });
        if (user.Id == User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value && role != ApplicationRoles.Admin)
            return Conflict(new { message = "An administrator cannot remove their own administrator role." });
        var current = await _users.GetRolesAsync(user);
        var previousRole = current.FirstOrDefault();
        var previousTeamId = user.TeamId;
        if (current.Contains(ApplicationRoles.Admin) && role != ApplicationRoles.Admin)
        {
            var adminCount = (await _users.GetUsersInRoleAsync(ApplicationRoles.Admin)).Count;
            if (adminCount <= 1) return Conflict(new { message = "At least one administrator account must remain." });
        }
        var remove = await _users.RemoveFromRolesAsync(user, current);
        if (!remove.Succeeded) return BadRequest(remove.Errors.Select(error => error.Description));
        var result = await _users.AddToRoleAsync(user, role);
        if (result.Succeeded)
        {
            if (role != ApplicationRoles.SupportEngineer)
            {
                user.TeamId = null;
                _db.TeamMembers.RemoveRange(await _db.TeamMembers.Where(member => member.UserId == user.Id).ToListAsync());
                await _users.UpdateAsync(user);
                await _db.SaveChangesAsync();
            }
            await _users.UpdateSecurityStampAsync(user);
            if (previousRole != role)
                _audit.Record(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                    "Role changed", "User", user.Id, $"From: {previousRole ?? "none"}; to: {role}", DateTime.UtcNow);
            if (previousTeamId != user.TeamId)
                _audit.Record(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                    "Team assignment changed", "User", user.Id,
                    $"From: {previousTeamId?.ToString() ?? "none"}; to: {user.TeamId?.ToString() ?? "none"}", DateTime.UtcNow);
            await _db.SaveChangesAsync();
        }
        return result.Succeeded ? Ok(new { user.Id, role }) : BadRequest(result.Errors);
    }

    private async Task<bool> PreventLastAdminDeactivationAsync(ApplicationUser user, bool isActive)
    {
        if (isActive || !await _users.IsInRoleAsync(user, ApplicationRoles.Admin)) return false;
        if (user.Id == User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value) return true;
        return (await _users.GetUsersInRoleAsync(ApplicationRoles.Admin)).Count <= 1;
    }

    private static string NormalizeRole(string role) => role.Trim() switch
    {
        ApplicationRoles.LegacyAdmin or ApplicationRoles.Admin => ApplicationRoles.Admin,
        "Manager" or ApplicationRoles.IncidentManager => ApplicationRoles.IncidentManager,
        "Support Engineer" or ApplicationRoles.SupportEngineer => ApplicationRoles.SupportEngineer,
        "Employee" or ApplicationRoles.Requester => ApplicationRoles.Requester,
        _ => role.Trim()
    };

    private async Task<Department?> GetOrCreateDepartmentAsync(string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var normalized = name.Trim();
        var department = await _db.Departments.FirstOrDefaultAsync(item => item.Name == normalized, cancellationToken);
        if (department is not null) return department;
        department = new Department { Name = normalized };
        _db.Departments.Add(department);
        return department;
    }
}
