using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Demo;

/// <summary>Adds or removes invented incidents, for development only. Safe to repeat.</summary>
public sealed class DemoDataSeeder(ResolveItDbContext db)
{
    public const string TicketPrefix = "DEMO-";
    private static readonly DateTime FirstDay = new(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Returns why demo data may not be written here, or null. The person must also type the name of the database,
    /// because a development environment can be connected to a production server by mistake.
    /// </summary>
    public static string? GetRefusal(bool isDevelopment, string? databaseName, string? confirmedName)
    {
        if (!isDevelopment) return "Demo data can only be used in the Development environment.";
        if (string.IsNullOrWhiteSpace(databaseName)) return "Demo data needs a SQL Server database. None is configured.";
        if (databaseName.Contains("prod", StringComparison.OrdinalIgnoreCase) || databaseName.Contains("live", StringComparison.OrdinalIgnoreCase))
            return $"'{databaseName}' looks like a production database.";
        return string.Equals(databaseName, confirmedName, StringComparison.OrdinalIgnoreCase) ? null
            : $"The configured database is '{databaseName}', not '{confirmedName}'. Nothing was changed.";
    }

    public async Task<int> SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = (await db.Incidents.Where(item => item.IsDemoData).Select(item => item.TicketNumber).ToListAsync(cancellationToken)).ToHashSet();
        var teams = await db.Teams.ToDictionaryAsync(team => team.Name, team => team.Id, cancellationToken);
        var categories = await db.IncidentCategories.ToDictionaryAsync(category => category.CategoryName, cancellationToken);
        var authorId = await (from link in db.UserRoles
                              join role in db.Roles on link.RoleId equals role.Id
                              where role.Name == "Admin"
                              orderby link.UserId
                              select link.UserId).FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Demo incidents need an administrator as their author. Create one first.");
        var missing = DemoIncidentCatalog.All.Select(item => item.Team).Distinct().Where(name => !teams.ContainsKey(name))
            .Concat(DemoIncidentCatalog.All.Select(item => item.Category).Distinct().Where(name => !categories.ContainsKey(name))).ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"These teams or categories do not exist: {string.Join(", ", missing)}.");

        var added = 0;
        foreach (var (item, index) in DemoIncidentCatalog.All.Select((item, index) => (item, index)))
        {
            var ticketNumber = $"{TicketPrefix}{index + 1:0000}";
            if (existing.Contains(ticketNumber)) continue;
            var created = FirstDay.AddDays(index * 5).AddMinutes(index * 37 % 480);
            var resolved = created.AddHours((int)item.Priority * 3 + index % 7);
            var incident = new Incident
            {
                TicketNumber = ticketNumber, Title = item.Title, Description = item.Description, Category = item.Category,
                CategoryId = categories[item.Category].CategoryId, Priority = item.Priority, Status = IncidentStatus.Resolved, TeamId = teams[item.Team],
                Application = item.Application, ErrorMessage = item.ErrorMessage, TroubleshootingSteps = item.TroubleshootingSteps,
                RootCause = item.RootCause, ResolutionSummary = item.Resolution, IsDemoData = true, CreatedByUserId = authorId,
                CreatedAtUtc = created, UpdatedAtUtc = resolved, ResolvedAtUtc = resolved
            };
            incident.History = new();
            incident.History.Record(incident.Status, authorId, "Demo data", "This incident was invented for demonstrations.", created);
            if (item.WorkNote is not null)
                incident.Comments.Add(new() { AuthorUserId = authorId, Body = item.WorkNote, IsInternal = true, CreatedAtUtc = resolved });
            db.Incidents.Add(incident);
            added++;
        }
        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>Removes demo incidents only, with everything attached to them. The indexer then removes their vectors.</summary>
    public async Task<int> RemoveAsync(CancellationToken cancellationToken = default)
    {
        var incidents = await db.Incidents.Where(item => item.IsDemoData && item.TicketNumber.StartsWith(TicketPrefix)).ToListAsync(cancellationToken);
        var ids = incidents.Select(item => item.Id).ToList();
        db.RemoveRange(await db.IncidentComments.Where(item => ids.Contains(item.IncidentId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.IncidentHistory.Where(item => ids.Contains(item.IncidentId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<IncidentAssignment>().Where(item => ids.Contains(item.IncidentId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<IncidentSla>().Where(item => ids.Contains(item.IncidentId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<ProblemIncidentLink>().Where(item => ids.Contains(item.IncidentId)).ToListAsync(cancellationToken));
        var reports = await db.AIInvestigations.Where(item => ids.Contains(item.IncidentId)).Select(item => item.Id).ToListAsync(cancellationToken);
        db.RemoveRange(await db.AIFeedback.Where(item => reports.Contains(item.ResponseId)).ToListAsync(cancellationToken));
        db.RemoveRange(incidents);
        await db.SaveChangesAsync(cancellationToken);
        return incidents.Count;
    }
}
