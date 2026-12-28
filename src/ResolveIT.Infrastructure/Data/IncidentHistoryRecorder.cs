using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data;

public static class IncidentHistoryRecorder
{
    /// <summary>Updates the one history row of the incident. Call it after changing the status, and save afterwards.</summary>
    public static async Task<IncidentHistoryStep> RecordHistoryAsync(this ResolveItDbContext db, Incident incident, string actorUserId,
        string action, string? details, DateTime now, string? oldValue = null, string? newValue = null, CancellationToken cancellationToken = default)
    {
        var history = db.IncidentHistory.Local.FirstOrDefault(item => item.IncidentId == incident.Id)
            ?? await db.IncidentHistory.FirstOrDefaultAsync(item => item.IncidentId == incident.Id, cancellationToken);
        if (history is null)
            db.IncidentHistory.Add(history = new IncidentHistory { IncidentId = incident.Id });
        return history.Record(incident.Status, actorUserId, action, details, now, oldValue, newValue);
    }
}
