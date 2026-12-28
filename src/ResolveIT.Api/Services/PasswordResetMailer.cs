using System.Collections.Concurrent;

namespace ResolveIT.Api.Services;

/// <summary>
/// Sends reset links in the background. The answer to the user then takes equally long, and looks the same,
/// whether the account exists or not and whether the mail server works or not.
/// </summary>
public sealed class PasswordResetMailer(IAccountEmailSender email, ILogger<PasswordResetMailer> logger)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, DateTime> _lastSent = new();

    /// <summary>Sends at most one link a minute to each account, so nobody can flood a mailbox.</summary>
    public void Send(string userId, string address, string resetUrl)
    {
        var now = DateTime.UtcNow;
        if (_lastSent.TryGetValue(userId, out var last) && now - last < Pause) return;
        _lastSent[userId] = now;
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await email.SendAsync(address, "Reset your ResolveIT password",
                    $"Someone asked to reset the password of your ResolveIT account.\n\nOpen this link within 2 hours to choose a new one. It works once:\n\n{resetUrl}\n\n" +
                    "If this was not you, ignore this email. Your password stays the same.", timeout.Token);
                logger.LogInformation("Password reset email sent for user {UserId}", userId);
            }
            catch (Exception error)
            {
                _lastSent.TryRemove(userId, out _); // Lets the user try again at once.
                logger.LogError(error, "Password reset email could not be sent for user {UserId}", userId);
            }
        });
    }
}
