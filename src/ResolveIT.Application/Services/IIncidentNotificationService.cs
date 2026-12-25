namespace ResolveIT.Application.Services;

public interface IIncidentNotificationService
{
    Task<IReadOnlyList<string>> GetManagerUserIdsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> GetTeamUserIdsAsync(Guid? teamId, CancellationToken cancellationToken);
    Task AddAsync(IEnumerable<string> userIds, string eventKey, string title, string message, string? link,
        DateTime createdAtUtc, CancellationToken cancellationToken);
}
