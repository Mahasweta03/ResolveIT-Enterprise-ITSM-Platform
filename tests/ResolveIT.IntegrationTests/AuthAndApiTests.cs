using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using Xunit;

namespace ResolveIT.IntegrationTests;

public class AuthAndApiTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory _factory;
    public AuthAndApiTests(TestApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task ProtectedEndpoint_ReturnsUnauthorized_WithoutToken()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/incidents");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DemoAdmin_CanLogin()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("expiresAtUtc", body);
    }

    [Fact]
    public async Task ProblemEndpoints_ReturnLinkedIncidentIdsWithoutEntityCycles()
    {
        var client = _factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", payload.AccessToken);

        var incidentId = Guid.NewGuid();
        var createResponse = await client.PostAsJsonAsync("/api/problems", new
        {
            title = "Linked problem test",
            description = "Problem detail serialization should remain cycle-safe.",
            status = 1
        });
        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        using var createdJson = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var problemId = createdJson.RootElement.GetProperty("id").GetGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            db.Set<ProblemIncidentLink>().Add(new ProblemIncidentLink { ProblemRecordId = problemId, IncidentId = incidentId });
            await db.SaveChangesAsync();
        }

        var listResponse = await client.GetAsync("/api/problems");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using var listJson = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var listedProblem = Assert.Single(listJson.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == problemId);
        Assert.Equal(incidentId, Assert.Single(listedProblem.GetProperty("incidentLinks").EnumerateArray())
            .GetProperty("incidentId").GetGuid());

        var detailResponse = await client.GetAsync($"/api/problems/{problemId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        using var detailJson = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal(incidentId, Assert.Single(detailJson.RootElement.GetProperty("incidentLinks").EnumerateArray())
            .GetProperty("incidentId").GetGuid());
    }

    [Fact]
    public async Task ChangeApprovalsAndOwnProfile_AreCycleSafeAndUpdateCorrectly()
    {
        var client = _factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", payload.AccessToken);

        var createChange = await client.PostAsJsonAsync("/api/changes", new
        {
            title = "Integration change",
            description = "A change used to verify approval details.",
            businessJustification = "Validate approval serialization.",
            riskAssessment = "Low",
            impactAssessment = "One test environment.",
            implementationPlan = "Apply the test change.",
            rollbackPlan = "Revert the test change.",
            plannedStartUtc = DateTime.UtcNow.AddDays(1),
            plannedEndUtc = DateTime.UtcNow.AddDays(1).AddHours(1),
            status = 1
        });
        Assert.Equal(HttpStatusCode.OK, createChange.StatusCode);
        using var createdJson = JsonDocument.Parse(await createChange.Content.ReadAsStringAsync());
        var changeId = createdJson.RootElement.GetProperty("id").GetGuid();

        var approveResponse = await client.PostAsJsonAsync($"/api/changes/{changeId}/approve", "Integration approval");
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        var listResponse = await client.GetAsync("/api/changes");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using var listJson = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var listedChange = Assert.Single(listJson.RootElement.EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == changeId);
        Assert.Equal(2, listedChange.GetProperty("status").GetInt32());
        Assert.True(Assert.Single(listedChange.GetProperty("approvals").EnumerateArray())
            .GetProperty("isApproved").GetBoolean());

        var profileClient = _factory.CreateClient();
        var email = $"profile-{Guid.NewGuid():N}@resolveit.local";
        var adminLogin = await profileClient.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@resolveit.local",
            password = "ResolveIT_Test_Admin_123!"
        });
        Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);
        var provisionResponse = await profileClient.PostAsJsonAsync("/api/users", new
        {
            displayName = "Profile Test User",
            email,
            role = "Employee",
            onboardingMethod = "temporaryPassword",
            activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, provisionResponse.StatusCode);
        using var provisionJson = JsonDocument.Parse(await provisionResponse.Content.ReadAsStringAsync());
        var temporaryPassword = provisionJson.RootElement.GetProperty("temporaryPassword").GetString()!;
        var profileLogin = await profileClient.PostAsJsonAsync("/api/auth/login", new { email, password = temporaryPassword });
        var profilePayload = await profileLogin.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(profilePayload);
        profileClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", profilePayload.AccessToken);

        var updateProfile = await profileClient.PutAsJsonAsync("/api/auth/profile", new { displayName = "Updated Profile User" });
        Assert.Equal(HttpStatusCode.OK, updateProfile.StatusCode);
        var meResponse = await profileClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        using var meJson = JsonDocument.Parse(await meResponse.Content.ReadAsStringAsync());
        Assert.Equal("Updated Profile User", meJson.RootElement.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task ReportsSummary_ReturnsMetricsForSelectedUtcRange()
    {
        var client = _factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", payload.AccessToken);

        var fromUtc = new DateTimeOffset(2035, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var toUtc = fromUtc.AddDays(1);
        var resolvedIncident = new Incident
        {
            TicketNumber = $"INC-REPORT-{Guid.NewGuid():N}",
            Title = "Resolved report incident",
            Description = "Report metric test incident.",
            Category = "Application",
            CreatedByUserId = "reports-test",
            Status = IncidentStatus.Resolved,
            CreatedAtUtc = fromUtc.AddHours(2).UtcDateTime,
            UpdatedAtUtc = fromUtc.AddHours(5).UtcDateTime,
            ResolvedAtUtc = fromUtc.AddHours(5).UtcDateTime
        };
        var reopenedIncident = new Incident
        {
            TicketNumber = $"INC-REPORT-{Guid.NewGuid():N}",
            Title = "Reopened report incident",
            Description = "Reopened report metric test incident.",
            Category = "Application",
            CreatedByUserId = "reports-test",
            Status = IncidentStatus.InProgress,
            CreatedAtUtc = fromUtc.AddHours(3).UtcDateTime,
            UpdatedAtUtc = fromUtc.AddHours(6).UtcDateTime
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            db.Incidents.AddRange(resolvedIncident, reopenedIncident);
            db.IncidentSlas.Add(new IncidentSla
            {
                IncidentId = resolvedIncident.Id,
                Incident = resolvedIncident,
                ResponseDeadlineUtc = fromUtc.AddHours(4).UtcDateTime,
                ResolutionDeadlineUtc = fromUtc.AddHours(8).UtcDateTime,
                RespondedAtUtc = fromUtc.AddHours(3).UtcDateTime,
                ResolvedAtUtc = fromUtc.AddHours(5).UtcDateTime
            });
            db.IncidentHistory.AddRange(
                new IncidentHistory
                {
                    IncidentId = reopenedIncident.Id,
                    ActorUserId = "reports-test",
                    Action = "Status changed",
                    Details = IncidentStatus.Resolved.ToString(),
                    CreatedAtUtc = fromUtc.AddHours(4).UtcDateTime
                },
                new IncidentHistory
                {
                    IncidentId = reopenedIncident.Id,
                    ActorUserId = "reports-test",
                    Action = "Reopened",
                    Details = "Incident reopened.",
                    CreatedAtUtc = fromUtc.AddHours(5).UtcDateTime
                });
            db.ProblemRecords.Add(new ProblemRecord
            {
                Title = "Report test problem",
                Description = "Problem count metric test.",
                CreatedAtUtc = fromUtc.AddHours(3).UtcDateTime,
                UpdatedAtUtc = fromUtc.AddHours(3).UtcDateTime
            });
            db.ChangeRequests.Add(new ChangeRequest
            {
                Title = "Report test completed change",
                Description = "Completed change metric test.",
                Status = ChangeStatus.Completed,
                RequestedByUserId = "reports-test",
                CreatedAtUtc = fromUtc.AddHours(2).UtcDateTime,
                UpdatedAtUtc = fromUtc.AddHours(6).UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        var range = $"?fromUtc={Uri.EscapeDataString(fromUtc.ToString("O"))}&toUtc={Uri.EscapeDataString(toUtc.ToString("O"))}";
        var response = await client.GetAsync($"/api/reports/summary{range}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reportJson = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var report = reportJson.RootElement;
        Assert.Equal(2, report.GetProperty("totalIncidents").GetInt32());
        Assert.Equal(2, report.GetProperty("resolvedIncidents").GetInt32());
        Assert.Equal(1, report.GetProperty("reopenedIncidents").GetInt32());
        Assert.Equal(180, report.GetProperty("meanTimeToResolveMinutes").GetDouble());
        Assert.Equal(50, report.GetProperty("reopenedRate").GetDouble());
        Assert.Equal(100, report.GetProperty("slaCompliance").GetDouble());
        Assert.Equal(1, report.GetProperty("problemRecords").GetInt32());
        Assert.Equal(1, report.GetProperty("changesCompleted").GetInt32());
    }

    [Fact]
    public async Task AuthenticatedUser_CanCreateIncident_WithInMemoryDatabase()
    {
        var client = _factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", payload.AccessToken);

        var response = await client.PostAsJsonAsync("/api/incidents", new
        {
            title = "Integration test incident",
            description = "Create request should succeed with the local in-memory provider.",
            category = "Application",
            priority = 1,
            teamId = (Guid?)null
        });

        Assert.True(response.StatusCode == HttpStatusCode.Created,
            $"Expected Created but received {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var incident = await response.Content.ReadFromJsonAsync<IncidentResponse>();
        Assert.NotNull(incident);
        Assert.StartsWith("INC-", incident.TicketNumber);

        var listResponse = await client.GetAsync("/api/incidents?pageSize=50");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = await listResponse.Content.ReadFromJsonAsync<IncidentListResponse>();
        Assert.NotNull(list);
        Assert.Contains(list.Items, item => item.TicketNumber == incident.TicketNumber);

        var detailsResponse = await client.GetAsync($"/api/incidents/{incident.Id}");
        Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);

        var teamId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var assignResponse = await client.PatchAsJsonAsync("/api/incidents/assign-team", new
        {
            incidentIds = new[] { incident.Id },
            teamId
        });
        Assert.True(assignResponse.StatusCode == HttpStatusCode.OK,
            $"Expected team assignment to succeed but got {(int)assignResponse.StatusCode}: {await assignResponse.Content.ReadAsStringAsync()}");
        var filteredResponse = await client.GetAsync($"/api/incidents?status=active&priority=1&teamId={teamId}&sort=slaDeadline");
        Assert.Equal(HttpStatusCode.OK, filteredResponse.StatusCode);
        var filteredList = await filteredResponse.Content.ReadFromJsonAsync<IncidentListResponse>();
        Assert.NotNull(filteredList);
        var assignedIncident = Assert.Single(filteredList.Items, item => item.TicketNumber == incident.TicketNumber);
        Assert.Equal("IT Operations", assignedIncident.TeamName);

        var progressResponse = await client.PatchAsJsonAsync($"/api/incidents/{incident.Id}/status", new { status = 2 });
        Assert.True(progressResponse.StatusCode == HttpStatusCode.OK,
            $"Expected status update to succeed but got {(int)progressResponse.StatusCode}: {await progressResponse.Content.ReadAsStringAsync()}");
        var reassignResponse = await client.PatchAsJsonAsync($"/api/incidents/{incident.Id}/assign", new
        {
            engineerUserId = (string?)null,
            teamId
        });
        Assert.Equal(HttpStatusCode.OK, reassignResponse.StatusCode);
        using var reassignedJson = JsonDocument.Parse(await reassignResponse.Content.ReadAsStringAsync());
        Assert.Equal(2, reassignedJson.RootElement.GetProperty("status").GetInt32());

        var slaMonitorResponse = await client.GetAsync("/api/sla/monitor");
        Assert.Equal(HttpStatusCode.OK, slaMonitorResponse.StatusCode);
        using var slaMonitorJson = JsonDocument.Parse(await slaMonitorResponse.Content.ReadAsStringAsync());
        var monitoredIncident = Assert.Single(slaMonitorJson.RootElement.GetProperty("incidents").EnumerateArray(),
            item => item.GetProperty("incidentId").GetGuid() == incident.Id);
        Assert.Equal(incident.TicketNumber, monitoredIncident.GetProperty("ticketNumber").GetString());
        Assert.True(slaMonitorJson.RootElement.GetProperty("metrics").TryGetProperty("responseSlaMet", out _));
        Assert.Equal(0, slaMonitorJson.RootElement.GetProperty("metrics").GetProperty("activeBreaches").GetInt32());
        Assert.True(monitoredIncident.TryGetProperty("responseDeadlineUtc", out _));
        Assert.True(monitoredIncident.TryGetProperty("resolutionDeadlineUtc", out _));

        var fromUtc = Uri.EscapeDataString(DateTime.UtcNow.Date.AddDays(-1).ToString("O"));
        var toUtc = Uri.EscapeDataString(DateTime.UtcNow.Date.AddDays(1).ToString("O"));
        var range = $"?fromUtc={fromUtc}&toUtc={toUtc}";
        var summaryResponse = await client.GetAsync($"/api/dashboard/summary{range}");
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        using var summaryJson = JsonDocument.Parse(await summaryResponse.Content.ReadAsStringAsync());
        Assert.True(summaryJson.RootElement.GetProperty("critical").GetInt32() >= 1);

        var trendResponse = await client.GetAsync($"/api/dashboard/trends{range}");
        Assert.Equal(HttpStatusCode.OK, trendResponse.StatusCode);
        using var trendJson = JsonDocument.Parse(await trendResponse.Content.ReadAsStringAsync());
        Assert.Contains(trendJson.RootElement.EnumerateArray(), point => point.GetProperty("created").GetInt32() >= 1);

        var queueResponse = await client.GetAsync($"/api/dashboard/priority-queue{range}");
        Assert.Equal(HttpStatusCode.OK, queueResponse.StatusCode);
        using var queueJson = JsonDocument.Parse(await queueResponse.Content.ReadAsStringAsync());
        Assert.Contains(queueJson.RootElement.EnumerateArray(),
            item => item.GetProperty("priorityValue").GetInt32() == 1 && item.GetProperty("count").GetInt32() >= 1);

        var watchlistResponse = await client.GetAsync($"/api/dashboard/critical-watchlist{range}");
        Assert.Equal(HttpStatusCode.OK, watchlistResponse.StatusCode);
        using var watchlistJson = JsonDocument.Parse(await watchlistResponse.Content.ReadAsStringAsync());
        Assert.Contains(watchlistJson.RootElement.EnumerateArray(),
            item => item.GetProperty("ticketNumber").GetString() == incident.TicketNumber);

        var performanceResponse = await client.GetAsync($"/api/dashboard/team-performance{range}");
        Assert.Equal(HttpStatusCode.OK, performanceResponse.StatusCode);

        var resolveByStatusResponse = await client.PatchAsJsonAsync($"/api/incidents/{incident.Id}/status", new
        {
            status = 4,
            resolutionSummary = "Service restored and verified using the monitoring dashboard."
        });
        Assert.Equal(HttpStatusCode.OK, resolveByStatusResponse.StatusCode);
        var resolvedMonitorResponse = await client.GetAsync("/api/sla/monitor");
        Assert.Equal(HttpStatusCode.OK, resolvedMonitorResponse.StatusCode);
        using var resolvedMonitorJson = JsonDocument.Parse(await resolvedMonitorResponse.Content.ReadAsStringAsync());
        var slaMetrics = resolvedMonitorJson.RootElement.GetProperty("metrics");
        Assert.Equal(1, slaMetrics.GetProperty("resolutionEvaluated").GetInt32());
        Assert.Equal(100, slaMetrics.GetProperty("resolutionSlaMet").GetDouble());

        var reopenResponse = await client.PostAsync($"/api/incidents/{incident.Id}/reopen", null);
        Assert.Equal(HttpStatusCode.OK, reopenResponse.StatusCode);
        var resolveResponse = await client.PostAsJsonAsync($"/api/incidents/{incident.Id}/resolve", new
        {
            resolutionSummary = "Service restored after the incident was reopened."
        });
        Assert.Equal(HttpStatusCode.OK, resolveResponse.StatusCode);
        var historyResponse = await client.GetAsync($"/api/incidents/{incident.Id}/history");
        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
        using var historyJson = JsonDocument.Parse(await historyResponse.Content.ReadAsStringAsync());
        Assert.Contains(historyJson.RootElement.EnumerateArray(),
            entry => entry.GetProperty("action").GetString() == "Reopened");
        Assert.Contains(historyJson.RootElement.EnumerateArray(),
            entry => entry.GetProperty("details").GetString() == IncidentStatus.Resolved.ToString());
    }

    private sealed record LoginResponse(string AccessToken);
    private sealed record IncidentResponse(Guid Id, string TicketNumber);
    private sealed record IncidentListResponse(IReadOnlyList<IncidentListItem> Items);
    private sealed record IncidentListItem(string TicketNumber, string? TeamName);
}
