using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Services;

public sealed class IncidentNotificationService(ResolveItDbContext db) : IIncidentNotificationService
{
    private static readonly string[] ManagerRoles =
    [
        ApplicationRoles.Admin,
        ApplicationRoles.LegacyAdmin,
        ApplicationRoles.IncidentManager
    ];

    public async Task<IReadOnlyList<string>> GetManagerUserIdsAsync(CancellationToken cancellationToken)
    {
        return await (from user in db.Users
                      join userRole in db.UserRoles on user.Id equals userRole.UserId
                      join role in db.Roles on userRole.RoleId equals role.Id
                      where user.IsActive && role.Name != null && ManagerRoles.Contains(role.Name)
                      select user.Id)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetTeamUserIdsAsync(Guid? teamId, CancellationToken cancellationToken)
    {
        if (!teamId.HasValue)
            return await GetManagerUserIdsAsync(cancellationToken);

        var teamLeadIds = db.Teams
            .Where(team => team.Id == teamId && team.TeamLeadUserId != null)
            .Select(team => team.TeamLeadUserId!);
        var memberIds = db.TeamMembers
            .Where(member => member.TeamId == teamId)
            .Select(member => member.UserId);
        var legacyMemberIds = db.Users
            .Where(user => user.TeamId == teamId)
            .Select(user => user.Id);
        var teamUserIds = await teamLeadIds.Union(memberIds).Union(legacyMemberIds).ToListAsync(cancellationToken);
        var activeTeamUserIds = await db.Users.AsNoTracking()
            .Where(user => user.IsActive && teamUserIds.Contains(user.Id))
            .Select(user => user.Id)
            .Distinct()
            .ToListAsync(cancellationToken);
        return activeTeamUserIds.Count > 0
            ? activeTeamUserIds
            : await GetManagerUserIdsAsync(cancellationToken);
    }

    public async Task AddAsync(IEnumerable<string> userIds, string eventKey, string title, string message, string? link,
        DateTime createdAtUtc, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(eventKey) || eventKey.Length > 200)
            throw new ArgumentException("A notification event key of at most 200 characters is required.", nameof(eventKey));

        var recipients = userIds.Where(userId => !string.IsNullOrWhiteSpace(userId)).Distinct().ToArray();
        if (recipients.Length == 0)
            return;

        var existingRecipients = await db.Notifications.AsNoTracking()
            .Where(notification => notification.DeduplicationKey == eventKey && recipients.Contains(notification.UserId))
            .Select(notification => notification.UserId)
            .ToListAsync(cancellationToken);
        var pendingRecipients = db.ChangeTracker.Entries<Notification>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.DeduplicationKey == eventKey)
            .Select(entry => entry.Entity.UserId);
        var knownRecipients = existingRecipients.Concat(pendingRecipients).ToHashSet(StringComparer.Ordinal);

        foreach (var userId in recipients)
        {
            if (!knownRecipients.Add(userId))
                continue;

            db.Notifications.Add(new Notification
            {
                UserId = userId,
                DeduplicationKey = eventKey,
                Title = title,
                Message = message,
                Link = link,
                CreatedAtUtc = createdAtUtc,
                UpdatedAtUtc = createdAtUtc
            });
        }
    }
}
