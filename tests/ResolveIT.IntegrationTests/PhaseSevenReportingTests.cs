using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;

namespace ResolveIT.IntegrationTests;

public sealed class PhaseSevenReportingTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    [Fact]
    public async Task ReportingAndAuditArePersistedAndScopedToAuthorizedTeams()
    {
        var admin = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var managerA = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var managerB = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var requester = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var engineerA = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var engineerB = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        using var adminClient = admin.Client;
        using var managerAClient = managerA.Client;
        using var managerBClient = managerB.Client;
        using var requesterClient = requester.Client;
        using var engineerAClient = engineerA.Client;
        using var engineerBClient = engineerB.Client;

        var suffix = Guid.NewGuid().ToString("N");
        var teamA = await CreateTeamAsync(adminClient, $"Phase 7 A {suffix}", managerA.User.Id);
        var teamB = await CreateTeamAsync(adminClient, $"Phase 7 B {suffix}", managerB.User.Id);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{teamA.Id}/members", new { userId = engineerA.User.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{teamB.Id}/members", new { userId = engineerB.User.Id })).StatusCode);

        var incidentA = await CreateIncidentAsync(requesterClient, $"Phase 7 incident A {suffix}");
        var incidentB = await CreateIncidentAsync(requesterClient, $"Phase 7 incident B {suffix}");
        Assert.Equal(HttpStatusCode.OK, (await managerAClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentA}/assign", new { engineerUserId = engineerA.User.Id, teamId = teamA.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await managerBClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentB}/assign", new { engineerUserId = engineerB.User.Id, teamId = teamB.Id })).StatusCode);

        using var managerATeams = JsonDocument.Parse(await managerAClient.GetStringAsync("/api/teams"));
        Assert.Equal(teamA.Id, managerATeams.RootElement[0].GetProperty("id").GetGuid());
        Assert.Single(managerATeams.RootElement.EnumerateArray());
        using var managerAIncidents = JsonDocument.Parse(await managerAClient.GetStringAsync(
            "/api/incidents?status=all&page=1&pageSize=100"));
        Assert.Contains(managerAIncidents.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == incidentA);
        Assert.DoesNotContain(managerAIncidents.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == incidentB);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await managerAClient.GetAsync($"/api/incidents/{incidentB}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerAClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentB}/assign", new { engineerUserId = engineerA.User.Id, teamId = teamA.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerAClient.GetAsync("/api/audit-logs")).StatusCode);

        using var managerSummary = JsonDocument.Parse(await managerAClient.GetStringAsync("/api/dashboard/manager-summary"));
        Assert.True(managerSummary.RootElement.GetProperty("open").GetInt32() >= 1);
        Assert.Single(managerSummary.RootElement.GetProperty("teamWorkload").EnumerateArray());
        using var engineerSummary = JsonDocument.Parse(await engineerAClient.GetStringAsync("/api/dashboard/engineer-summary"));
        Assert.Equal(1, engineerSummary.RootElement.GetProperty("assigned").GetInt32());

        using var firstPage = JsonDocument.Parse(await adminClient.GetStringAsync(
            $"/api/audit-logs?search={suffix}&page=1&pageSize=1"));
        using var secondPage = JsonDocument.Parse(await adminClient.GetStringAsync(
            $"/api/audit-logs?search={suffix}&page=2&pageSize=1"));
        Assert.True(firstPage.RootElement.GetProperty("total").GetInt32() >= 2);
        Assert.Equal(1, firstPage.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, secondPage.RootElement.GetProperty("items").GetArrayLength());
        Assert.NotEqual(
            firstPage.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid(),
            secondPage.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid());
        using var incidentAudit = JsonDocument.Parse(await adminClient.GetStringAsync(
            $"/api/audit-logs?search={incidentA}&pageSize=100"));
        var actions = incidentAudit.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("action").GetString()).ToArray();
        Assert.Contains("Incident created", actions);
        Assert.Contains("Incident assigned", actions);

        using var adminSummary = JsonDocument.Parse(await adminClient.GetStringAsync("/api/dashboard/admin-summary"));
        Assert.True(adminSummary.RootElement.GetProperty("totalUsers").GetInt32() >= 6);
        Assert.True(adminSummary.RootElement.GetProperty("totalIncidents").GetInt32() >= 2);
    }

    private async Task<(ApplicationUser User, HttpClient Client)> CreateRoleClientAsync(string role)
    {
        var email = $"phase7-{Guid.NewGuid():N}@resolveit.local";
        ApplicationUser user;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            user = new ApplicationUser { UserName = email, Email = email, DisplayName = role + " phase 7", EmailConfirmed = true };
            var created = await userManager.CreateAsync(user, "PhaseSevenTest123!");
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            var assignedRole = await userManager.AddToRoleAsync(user, role);
            Assert.True(assignedRole.Succeeded, string.Join("; ", assignedRole.Errors.Select(error => error.Description)));
        }

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "PhaseSevenTest123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (user, client);
    }

    private static async Task<TeamResponse> CreateTeamAsync(HttpClient client, string name, string managerId)
    {
        var response = await client.PostAsJsonAsync("/api/teams", new
        {
            name,
            description = "Phase 7 team-scope test",
            teamLeadUserId = managerId,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<TeamResponse>()
            ?? throw new InvalidOperationException("The team API returned no response body.");
    }

    private static async Task<Guid> CreateIncidentAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("/api/incidents", new
        {
            title,
            description = "Create a persisted incident for reporting scope validation.",
            category = "Application",
            priority = 3,
            teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return payload.RootElement.GetProperty("id").GetGuid();
    }

    private sealed record TeamResponse(Guid Id, string Name);
}
