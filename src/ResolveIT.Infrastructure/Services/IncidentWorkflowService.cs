using System.Data;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Services;

public sealed class IncidentWorkflowService(ResolveItDbContext db, IIncidentNotificationService notifications,
    IAuditLogService audit) : IIncidentWorkflowService
{
    private static readonly SemaphoreSlim TicketNumberLock = new(1, 1);

    public async Task<Incident> CreateAsync(CreateIncidentRequest request, string actorUserId, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(request.Priority))
            throw new InvalidOperationException("Unknown incident priority.");
        if (request.TeamId.HasValue && !await db.Teams.AnyAsync(team => team.Id == request.TeamId && team.IsActive, cancellationToken))
            throw new InvalidOperationException("The selected team does not exist or is inactive.");

        var categoryName = request.Category.Trim();
        var category = await db.IncidentCategories.FirstOrDefaultAsync(item => item.IsActive && item.CategoryName == categoryName, cancellationToken);
        if (category is null)
            throw new InvalidOperationException("The selected incident category does not exist or is inactive.");

        var policy = await db.SlaPolicies.FirstOrDefaultAsync(item => item.Priority == request.Priority && item.IsActive, cancellationToken);
        if (policy is null)
            throw new InvalidOperationException("There is no active SLA policy for this priority.");

        await TicketNumberLock.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : null;

            var sequence = await db.TicketSequences.FirstAsync(item => item.Name == "Incident", cancellationToken);
            var ticketNumber = $"INC-{sequence.NextNumber++}";
            var now = DateTime.UtcNow;
            var incident = new Incident
            {
                TicketNumber = ticketNumber,
                Title = request.Title.Trim(),
                Description = request.Description.Trim(),
                CategoryId = category.CategoryId,
                Category = category.CategoryName,
                CategoryRecord = category,
                Priority = request.Priority,
                Application = Optional(request.Application),
                ErrorMessage = Optional(request.ErrorMessage),
                CreatedByUserId = actorUserId,
                TeamId = request.TeamId,
                Status = IncidentStatus.New,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                Sla = new IncidentSla
                {
                    SlaPolicyId = policy.Id,
                    ResponseDeadlineUtc = now.AddMinutes(policy.ResponseMinutes),
                    ResolutionDeadlineUtc = now.AddMinutes(policy.ResolutionMinutes)
                }
            };
            incident.History.Add(new IncidentHistory
            {
                ActorUserId = actorUserId,
                Action = "Created",
                Details = $"Ticket {ticketNumber} created",
                NewValue = IncidentStatus.New.ToString(),
                CreatedAtUtc = now
            });
            db.Incidents.Add(incident);
            audit.Record(actorUserId, "Incident created", "Incident", incident.Id.ToString(),
                $"Ticket: {ticketNumber}; priority: {incident.Priority}; category: {category.CategoryName}", now);
            var recipients = await notifications.GetManagerUserIdsAsync(cancellationToken);
            if (incident.TeamId.HasValue)
                recipients = recipients.Concat(await notifications.GetTeamUserIdsAsync(incident.TeamId, cancellationToken))
                    .Distinct(StringComparer.Ordinal).ToArray();
            await notifications.AddAsync(recipients, $"incident:{incident.Id}:created", "New incident",
                $"{incident.TicketNumber} was created and is awaiting assignment.", $"/incidents/{incident.Id}",
                now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return incident;
        }
        finally
        {
            TicketNumberLock.Release();
        }
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
