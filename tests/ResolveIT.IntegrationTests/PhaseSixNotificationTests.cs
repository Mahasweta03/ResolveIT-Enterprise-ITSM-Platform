using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.IntegrationTests;

public sealed class PhaseSixNotificationTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    [Fact]
    public async Task LifecycleNotificationsArePersistedAndInternalNotesDoNotNotifyEmployees()
    {
        var requester = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var manager = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var admin = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var engineer = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        using var requesterClient = requester.Client;
        using var managerClient = manager.Client;
        using var adminClient = admin.Client;
        using var engineerClient = engineer.Client;

        var suffix = Guid.NewGuid().ToString("N");
        var teamResponse = await adminClient.PostAsJsonAsync("/api/teams", new
        {
            name = $"Phase 6 lifecycle {suffix}",
            description = "Notification integration test",
            teamLeadUserId = manager.User.Id,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{team.Id}/members", new { userId = engineer.User.Id })).StatusCode);

        var createdResponse = await requesterClient.PostAsJsonAsync("/api/incidents", new
        {
            title = $"Phase 6 lifecycle {suffix}",
            description = "Persist event notifications and protect internal notes.",
            category = "Application",
            priority = (int)IncidentPriority.P3Medium,
            teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        using var created = JsonDocument.Parse(await createdResponse.Content.ReadAsStringAsync());
        var incidentId = created.RootElement.GetProperty("id").GetGuid();
        var incidentLink = $"/incidents/{incidentId}";

        var managerNotifications = await GetNotificationsAsync(managerClient);
        var createdNotification = Assert.Single(managerNotifications,
            item => item.Link == incidentLink && item.Title == "New incident");
        Assert.Equal(HttpStatusCode.NotFound, (await requesterClient.PatchAsync(
            $"/api/notifications/{createdNotification.Id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PatchAsync(
            $"/api/notifications/{createdNotification.Id}/read", null)).StatusCode);

        var assignment = await managerClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            engineerUserId = engineer.User.Id,
            teamId = team.Id
        });
        Assert.Equal(HttpStatusCode.OK, assignment.StatusCode);
        Assert.Contains(await GetNotificationsAsync(engineerClient),
            item => item.Link == incidentLink && item.Title == "Incident assigned");

        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentId}/status", new { status = (int)IncidentStatus.InProgress })).StatusCode);
        Assert.Contains(await GetNotificationsAsync(requesterClient),
            item => item.Link == incidentLink && item.Title == "Engineer started work");

        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/comments", new { body = "Private diagnostic detail", isInternal = true })).StatusCode);
        Assert.DoesNotContain(await GetNotificationsAsync(requesterClient),
            item => item.Link == incidentLink && item.Title == "New public comment");
        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/comments", new { body = "Public progress update", isInternal = false })).StatusCode);
        Assert.Contains(await GetNotificationsAsync(requesterClient),
            item => item.Link == incidentLink && item.Title == "New public comment");

        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/resolve",
            new { resolutionSummary = "The service has been restored and verified." })).StatusCode);
        Assert.Contains(await GetNotificationsAsync(requesterClient),
            item => item.Link == incidentLink && item.Title == "Incident resolved");
        Assert.Equal(HttpStatusCode.OK, (await requesterClient.PostAsync(
            $"/api/incidents/{incidentId}/reopen", null)).StatusCode);
        Assert.Contains(await GetNotificationsAsync(managerClient),
            item => item.Link == incidentLink && item.Title == "Incident reopened");
    }

    [Fact]
    public async Task SlaMonitorPersistsTeamWarningsAndManagerBreachesOnlyOnce()
    {
        var requester = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var manager = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var admin = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var engineer = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        using var requesterClient = requester.Client;
        using var managerClient = manager.Client;
        using var adminClient = admin.Client;
        using var engineerClient = engineer.Client;

        var suffix = Guid.NewGuid().ToString("N");
        var teamResponse = await adminClient.PostAsJsonAsync("/api/teams", new
        {
            name = $"Phase 6 SLA {suffix}",
            description = "SLA notification integration test",
            teamLeadUserId = manager.User.Id,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{team.Id}/members", new { userId = engineer.User.Id })).StatusCode);

        var createdResponse = await requesterClient.PostAsJsonAsync("/api/incidents", new
        {
            title = $"Phase 6 SLA {suffix}",
            description = "Short deadline for the monitored SLA test.",
            category = "Application",
            priority = (int)IncidentPriority.P3Medium,
            teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        using var created = JsonDocument.Parse(await createdResponse.Content.ReadAsStringAsync());
        var incidentId = created.RootElement.GetProperty("id").GetGuid();
        var now = DateTime.UtcNow;
        Guid slaId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            var incident = await db.Incidents.SingleAsync(item => item.Id == incidentId);
            incident.TeamId = team.Id;
            var sla = await db.IncidentSlas.SingleAsync(item => item.IncidentId == incidentId);
            sla.ResponseDeadlineUtc = now.AddMinutes(2);
            sla.ResolutionDeadlineUtc = now.AddMinutes(4);
            slaId = sla.Id;
            await db.SaveChangesAsync();
        }

        var monitor = new SlaMonitorService(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SlaMonitorService>.Instance);
        await monitor.CheckOnceAsync(now);
        await monitor.CheckOnceAsync(now);
        Assert.Contains(await GetNotificationsAsync(engineerClient),
            item => item.Title == "SLA deadline approaching" && item.Link == $"/incidents/{incidentId}");

        await monitor.CheckOnceAsync(now.AddMinutes(3));
        await monitor.CheckOnceAsync(now.AddMinutes(5));
        await monitor.CheckOnceAsync(now.AddMinutes(5));
        Assert.Contains(await GetNotificationsAsync(managerClient),
            item => item.Title == "SLA breach" && item.Link == $"/incidents/{incidentId}");

        using var resultScope = factory.Services.CreateScope();
        var resultDb = resultScope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var histories = await resultDb.EscalationHistories.Where(item => item.IncidentId == incidentId).ToListAsync();
        Assert.Equal(4, histories.Count);
        Assert.Equal(4, histories.Select(item => item.EventKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, histories.Count(item => item.EventType == "Warning"));
        Assert.Equal(2, histories.Count(item => item.EventType == "Breach"));
        var eventKeys = histories.Select(item => item.EventKey).ToArray();
        var persistedNotifications = await resultDb.Notifications
            .Where(item => item.DeduplicationKey != null && eventKeys.Contains(item.DeduplicationKey))
            .ToListAsync();
        Assert.All(histories, history => Assert.Contains(persistedNotifications,
            notification => notification.DeduplicationKey == history.EventKey));
        Assert.Equal(persistedNotifications.Count, persistedNotifications
            .Select(notification => (notification.UserId, notification.DeduplicationKey))
            .Distinct()
            .Count());

        var persistedSla = await resultDb.IncidentSlas.SingleAsync(item => item.Id == slaId);
        Assert.True(persistedSla.ResponseBreached);
        Assert.True(persistedSla.ResolutionBreached);
    }

    private async Task<(ApplicationUser User, HttpClient Client)> CreateRoleClientAsync(string role)
    {
        var email = $"phase6-{Guid.NewGuid():N}@resolveit.local";
        ApplicationUser user;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            user = new ApplicationUser { UserName = email, Email = email, DisplayName = role + " phase 6", EmailConfirmed = true };
            var created = await userManager.CreateAsync(user, "PhaseSixTest123!");
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            var assignedRole = await userManager.AddToRoleAsync(user, role);
            Assert.True(assignedRole.Succeeded, string.Join("; ", assignedRole.Errors.Select(error => error.Description)));
        }

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "PhaseSixTest123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return (user, client);
    }

    private static async Task<List<NotificationResponse>> GetNotificationsAsync(HttpClient client)
    {
        var response = await client.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");
        return response ?? throw new InvalidOperationException("The notifications endpoint returned no response body.");
    }

    private sealed record LoginResponse(string AccessToken);
    private sealed record TeamResponse(Guid Id, string Name);
    private sealed record NotificationResponse(Guid Id, string Title, string Message, bool IsRead, string? Link, DateTime CreatedAtUtc);
}
