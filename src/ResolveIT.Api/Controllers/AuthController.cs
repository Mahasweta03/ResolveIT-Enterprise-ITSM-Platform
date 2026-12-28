using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private const string AccountSetupPurpose = "ResolveIT.AccountSetup";
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IConfiguration _config;
    private readonly IAccountEmailSender _email;
    private readonly IWebHostEnvironment _environment;
    private readonly PasswordResetMailer _resetMailer;

    public AuthController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signInManager,
        IConfiguration config, IAccountEmailSender email, IWebHostEnvironment environment,
        PasswordResetMailer resetMailer)
    {
        _users = users;
        _signInManager = signInManager;
        _config = config;
        _email = email;
        _environment = environment;
        _resetMailer = resetMailer;
    }

    // Public registration is intentionally disabled. Accounts are provisioned by an administrator.
    [HttpPost("register")]
    [AllowAnonymous]
    public IActionResult Register() => StatusCode(StatusCodes.Status410Gone,
        new { message = "Public registration is disabled. Ask a ResolveIT administrator for an account invitation." });

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(AuthRequest request)
    {
        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        var user = await _users.FindByEmailAsync(normalizedEmail);
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return Unauthorized(new { message = "Invalid email or password." });

        var signIn = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!signIn.Succeeded)
            return Unauthorized(new { message = "Invalid email or password." });

        var roles = await _users.GetRolesAsync(user);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.DisplayName),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new("security_stamp", await _users.GetSecurityStampAsync(user) ?? string.Empty)
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var lifetimeMinutes = Math.Clamp(_config.GetValue("Jwt:AccessTokenMinutes", 30), 5, 60);
        var expiresAtUtc = DateTime.UtcNow.AddMinutes(lifetimeMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        var token = new JwtSecurityToken(_config["Jwt:Issuer"] ?? "ResolveIT", _config["Jwt:Audience"] ?? "ResolveIT",
            claims, expires: expiresAtUtc,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        var compactToken = new JwtSecurityTokenHandler().WriteToken(token);
        // The mobile app runs on another origin, where the cookie would not be sent. It gets the token itself instead.
        // Browsers never receive the token in a form that scripts can read.
        var isMobileApp = Request.Headers["X-ResolveIT-Client"] == "app";
        if (!isMobileApp)
            Response.Cookies.Append(AuthCookieDefaults.Name, compactToken, SessionCookieOptions(expiresAtUtc));

        return Ok(new
        {
            expiresAtUtc,
            accessToken = isMobileApp ? compactToken : null,
            user = new { user.Id, user.DisplayName, user.Email, user.EmployeeId, user.Department, user.MustChangePassword, roles }
        });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = id is null ? null : await _users.FindByIdAsync(id);
        if (user is not null) await _users.UpdateSecurityStampAsync(user);
        Response.Cookies.Delete(AuthCookieDefaults.Name, SessionCookieOptions(DateTime.UtcNow.AddMinutes(-1)));
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = id is null ? null : await _users.FindByIdAsync(id);
        if (user is null || !user.IsActive) return Unauthorized();
        var roles = await _users.GetRolesAsync(user);
        return Ok(new UserProfileResponse(user.Id, user.DisplayName, user.Email, roles.ToArray(), user.EmployeeId, user.Department, user.MustChangePassword));
    }

    [HttpPut("profile")]
    [Authorize]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request)
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = id is null ? null : await _users.FindByIdAsync(id);
        if (user is null || !user.IsActive) return Unauthorized();

        user.DisplayName = request.DisplayName.Trim();
        user.Department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim();
        user.UpdatedAtUtc = DateTime.UtcNow;
        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded)
            return BadRequest(new { message = "Profile update failed.", errors = result.Errors.Select(error => error.Description) });

        var roles = await _users.GetRolesAsync(user);
        return Ok(new UserProfileResponse(user.Id, user.DisplayName, user.Email, roles.ToArray(), user.EmployeeId, user.Department));
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = id is null ? null : await _users.FindByIdAsync(id);
        if (user is null || !user.IsActive) return Unauthorized();

        var result = await _users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(new { message = "Password update failed.", errors = result.Errors.Select(error => error.Description) });
        user.MustChangePassword = false;
        await _users.UpdateAsync(user);
        return Ok(new { message = "Password updated. Sign in again with your new password." });
    }

    [HttpPost("setup-password")]
    [AllowAnonymous]
    public async Task<IActionResult> SetupPassword(CompleteAccountSetupRequest request)
    {
        var user = await _users.FindByIdAsync(request.UserId);
        if (user is null || user.EmailConfirmed || await _users.HasPasswordAsync(user) ||
            !await _users.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, AccountSetupPurpose, request.Token))
            return BadRequest(new { message = "This invitation is invalid or has expired. Ask an administrator for a new invitation." });

        var result = await _users.AddPasswordAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { message = "The password does not meet the security requirements.", errors = result.Errors.Select(error => error.Description) });

        user.EmailConfirmed = true;
        user.IsActive = true;
        user.UpdatedAtUtc = DateTime.UtcNow;
        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
            return BadRequest(new { message = "The account could not be activated. Ask an administrator for help." });
        await _users.UpdateSecurityStampAsync(user);
        return Ok(new { message = "Your account is ready. You can now sign in." });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(PasswordRecoveryRequest request)
    {
        // The same answer for every address, so nobody can find out who has an account.
        if (!_email.IsConfigured && !_environment.IsDevelopment())
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Password reset by email is not set up. Ask an administrator for help." });
        const string message = "If an active account exists for that email, a reset link is on its way. It works for 2 hours. Check your spam folder too.";
        var user = await _users.FindByEmailAsync(request.Email.Trim());
        string? developmentResetUrl = null;
        if (user is not null && user.IsActive && user.EmailConfirmed)
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var resetUrl = BuildAccountUrl("/account/reset-password", user.Id, token);
            if (_email.IsConfigured)
                _resetMailer.Send(user.Id, user.Email!, resetUrl);
            else
                developmentResetUrl = resetUrl;
        }

        return Ok(new { message, developmentResetUrl });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var user = await _users.FindByIdAsync(request.UserId);
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return BadRequest(new { message = "This reset link is invalid or has expired." });

        var result = await _users.ResetPasswordAsync(user, request.Token, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { message = "This reset link is invalid or has expired, or the password does not meet security requirements.", errors = result.Errors.Select(error => error.Description) });

        user.MustChangePassword = false;
        user.UpdatedAtUtc = DateTime.UtcNow;
        await _users.UpdateAsync(user);
        // The link proves who it is. Otherwise a user who guessed too often could not sign in with the new password.
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await _users.UpdateSecurityStampAsync(user);
        return Ok(new { message = "Password updated. Sign in with your new password." });
    }

    private CookieOptions SessionCookieOptions(DateTime expiresAtUtc) => new()
    {
        HttpOnly = true,
        Secure = (!_environment.IsDevelopment() && !_environment.IsEnvironment("Testing")) || Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
        Expires = expiresAtUtc
    };

    private string BuildAccountUrl(string path, string userId, string token)
    {
        var baseUrl = (_config["Client:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        return $"{baseUrl}{path}?userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}";
    }
}
