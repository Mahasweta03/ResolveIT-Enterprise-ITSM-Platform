using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Application.Services;

namespace ResolveIT.Api.Services;

public sealed class SlaMonitorService : BackgroundService
{
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(30);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SlaMonitorService> _logger;

    public SlaMonitorService(IServiceScopeFactory scopeFactory, ILogger<SlaMonitorService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task CheckOnceAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("The SLA check timestamp must be UTC.", nameof(nowUtc));

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var notifications = scope.ServiceProvider.GetRequiredService<IIncidentNotificationService>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
        var slas = await db.IncidentSlas
            .Include(sla => sla.Incident)
            .ToListAsync(cancellationToken);

        var recordedEventKeys = (await db.EscalationHistories.AsNoTracking()
            .Select(history => history.EventKey)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

        foreach (var sla in slas)
        {
            var incident = sla.Incident;
            var responseAt = sla.RespondedAtUtc;
            var resolutionAt = sla.ResolvedAtUtc ?? incident.ResolvedAtUtc;

            var responseBreached = responseAt is null
                ? nowUtc > sla.ResponseDeadlineUtc
                : responseAt > sla.ResponseDeadlineUtc;
            var resolutionBreached = resolutionAt is null
                ? nowUtc > sla.ResolutionDeadlineUtc
                : resolutionAt > sla.ResolutionDeadlineUtc;

            if (responseBreached)
            {
                sla.ResponseBreached = true;
                await RecordEventAsync(db, notifications, audit, recordedEventKeys, sla, "Response", "Breach",
                    sla.ResponseDeadlineUtc, incident, nowUtc, cancellationToken);
            }
            else if (responseAt is null && sla.ResponseDeadlineUtc <= nowUtc + WarningWindow)
            {
                await RecordEventAsync(db, notifications, audit, recordedEventKeys, sla, "Response", "Warning",
                    sla.ResponseDeadlineUtc, incident, nowUtc, cancellationToken);
            }

            if (resolutionBreached)
            {
                sla.ResolutionBreached = true;
                await RecordEventAsync(db, notifications, audit, recordedEventKeys, sla, "Resolution", "Breach",
                    sla.ResolutionDeadlineUtc, incident, nowUtc, cancellationToken);
            }
            else if (resolutionAt is null && incident.Status is not (Domain.Enums.IncidentStatus.Resolved or Domain.Enums.IncidentStatus.Closed) &&
                     sla.ResolutionDeadlineUtc <= nowUtc + WarningWindow)
            {
                await RecordEventAsync(db, notifications, audit, recordedEventKeys, sla, "Resolution", "Warning",
                    sla.ResolutionDeadlineUtc, incident, nowUtc, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckOnceAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "SLA monitor check failed; it will retry on the next interval.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private static async Task RecordEventAsync(ResolveItDbContext db, IIncidentNotificationService notifications,
        IAuditLogService audit, HashSet<string> recordedEventKeys, IncidentSla sla, string stage, string eventType, DateTime deadlineUtc,
        Incident incident, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var eventKey = $"sla:{sla.Id}:{stage.ToLowerInvariant()}:{eventType.ToLowerInvariant()}:{deadlineUtc.Ticks}";
        if (!recordedEventKeys.Add(eventKey))
            return;

        db.EscalationHistories.Add(new EscalationHistory
        {
            IncidentId = incident.Id,
            EventKey = eventKey,
            SlaStage = stage,
            EventType = eventType,
            DeadlineUtc = deadlineUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });
        audit.Record(null, $"SLA {stage} {eventType}", "Incident", incident.Id.ToString(),
            $"Deadline UTC: {deadlineUtc:O}; event: {eventKey}", nowUtc);

        var isBreach = eventType == "Breach";
        var recipients = isBreach
            ? await notifications.GetManagerUserIdsAsync(cancellationToken)
            : await notifications.GetTeamUserIdsAsync(incident.TeamId, cancellationToken);
        var stageName = stage.ToLowerInvariant();
        await notifications.AddAsync(recipients, eventKey,
            isBreach ? "SLA breach" : "SLA deadline approaching",
            isBreach
                ? $"{incident.TicketNumber} has breached its {stageName} SLA."
                : $"{incident.TicketNumber} is approaching its {stageName} SLA deadline.",
            $"/incidents/{incident.Id}", nowUtc, cancellationToken);
    }
}
