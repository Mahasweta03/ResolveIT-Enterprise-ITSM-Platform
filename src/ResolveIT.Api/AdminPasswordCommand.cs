using Microsoft.AspNetCore.Identity;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api;

/// <summary>
/// "--reset-admin-password" gives the administrator in SeedAdmin:Email the password in SeedAdmin:Password, unlocks the account and exits.
/// It is for people who can already read the server's configuration, when the password is lost and no email is set up.
/// </summary>
public static class AdminPasswordCommand
{
    public const string Argument = "--reset-admin-password";

    public static async Task RunAsync(IServiceProvider services, string? email, string? password)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set SeedAdmin:Email and SeedAdmin:Password first.");
        var admin = await users.FindByEmailAsync(email);
        if (admin is null || !await users.IsInRoleAsync(admin, ApplicationRoles.Admin))
            throw new InvalidOperationException("The configured account is not an administrator.");

        // Checks the password rules, and ends all sessions of the account.
        Check(await users.ResetPasswordAsync(admin, await users.GeneratePasswordResetTokenAsync(admin), password));
        Check(await users.SetLockoutEndDateAsync(admin, null));
        Check(await users.ResetAccessFailedCountAsync(admin));
        scope.ServiceProvider.GetRequiredService<IAuditLogService>().Record(admin.Id, "Admin password reset", "User", admin.Id,
            "Reset with the command on the server.", DateTime.UtcNow);
        await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().SaveChangesAsync();
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
    }
}
