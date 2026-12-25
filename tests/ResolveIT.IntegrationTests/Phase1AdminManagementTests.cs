using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ResolveIT.IntegrationTests;

public sealed class Phase1AdminManagementTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    [Fact]
    public async Task AdminCanProvisionUsersManageTeamsCategoriesAndSlaAcrossRequests()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var engineerWithoutTeam = await client.PostAsJsonAsync("/api/users", new
        {
            displayName = "Invalid Engineer", email = "invalid.engineer@resolveit.local", role = "Support Engineer",
            onboardingMethod = "activationLink", activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, engineerWithoutTeam.StatusCode);

        var departmentResponse = await client.PostAsJsonAsync("/api/departments", new { name = "Operations Phase One", isActive = true });
        Assert.Equal(HttpStatusCode.Created, departmentResponse.StatusCode);

        var managerResponse = await client.PostAsJsonAsync("/api/users", new
        {
            displayName = "Phase One Manager", email = "phase1.manager@resolveit.local", role = "Manager",
            department = "Operations Phase One", jobTitle = "Incident Manager", onboardingMethod = "temporaryPassword", activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, managerResponse.StatusCode);
        using var managerJson = JsonDocument.Parse(await managerResponse.Content.ReadAsStringAsync());
        var managerId = managerJson.RootElement.GetProperty("id").GetString()!;
        Assert.True(managerJson.RootElement.TryGetProperty("departmentId", out _));
        Assert.True(managerJson.RootElement.GetProperty("temporaryPassword").GetString()?.Length >= 12);
        var managerDetails = await client.GetFromJsonAsync<JsonElement>($"/api/users/{managerId}");
        Assert.Contains("IncidentManager", managerDetails.GetProperty("roles").EnumerateArray().Select(item => item.GetString()));

        var teamResponse = await client.PostAsJsonAsync("/api/teams", new { name = "Phase One Support", description = "Created by workflow verification", teamLeadUserId = managerId, isActive = true });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        using var teamJson = JsonDocument.Parse(await teamResponse.Content.ReadAsStringAsync());
        var teamId = teamJson.RootElement.GetProperty("id").GetGuid();

        var engineerResponse = await client.PostAsJsonAsync("/api/users", new
        {
            displayName = "Phase One Engineer", email = "phase1.engineer@resolveit.local", role = "Support Engineer",
            department = "Operations Phase One", jobTitle = "Support Engineer", teamId, onboardingMethod = "activationLink", activateImmediately = true
        });
        if (engineerResponse.StatusCode != HttpStatusCode.Created)
            Assert.Fail($"Engineer provisioning failed: {await engineerResponse.Content.ReadAsStringAsync()}");
        using var engineerJson = JsonDocument.Parse(await engineerResponse.Content.ReadAsStringAsync());
        var engineerId = engineerJson.RootElement.GetProperty("id").GetString()!;
        var teamMembers = await client.GetFromJsonAsync<JsonElement[]>($"/api/teams/{teamId}/members");
        Assert.Contains(teamMembers!, member => member.GetProperty("id").GetString() == engineerId);

        var categoryResponse = await client.PostAsJsonAsync("/api/categories", new { categoryName = "Phase One Category", description = "Workflow verification", isActive = true });
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);
        using var categoryJson = JsonDocument.Parse(await categoryResponse.Content.ReadAsStringAsync());
        var categoryId = categoryJson.RootElement.GetProperty("categoryId").GetGuid();
        var renameCategory = await client.PutAsJsonAsync($"/api/categories/{categoryId}",
            new { categoryName = "Phase One Category Renamed", description = "Workflow verification", isActive = true });
        Assert.Equal(HttpStatusCode.OK, renameCategory.StatusCode);
        var categoryList = await client.GetFromJsonAsync<JsonElement[]>("/api/categories");
        Assert.Contains(categoryList!, category => category.GetProperty("categoryId").GetGuid() == categoryId &&
            category.GetProperty("categoryName").GetString() == "Phase One Category Renamed");

        var policies = await client.GetFromJsonAsync<JsonElement[]>("/api/sla/policies");
        var policy = Assert.Single(policies!, item => item.GetProperty("priority").GetInt32() == 3);
        var policyId = policy.GetProperty("id").GetGuid();
        var policyUpdate = await client.PutAsJsonAsync($"/api/sla/policies/{policyId}", new { priority = 3, name = "P3 Medium Phase One", responseMinutes = 250, resolutionMinutes = 1440, isActive = true });
        Assert.Equal(HttpStatusCode.OK, policyUpdate.StatusCode);
        var policiesAfterRefresh = await client.GetFromJsonAsync<JsonElement[]>("/api/sla/policies");
        Assert.Contains(policiesAfterRefresh!, item => item.GetProperty("id").GetGuid() == policyId && item.GetProperty("responseMinutes").GetInt32() == 250);

        var deactivate = await client.PatchAsJsonAsync($"/api/users/{engineerId}/status", false);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        var assign = await client.PostAsJsonAsync($"/api/teams/{teamId}/members", new { userId = engineerId });
        Assert.Equal(HttpStatusCode.NotFound, assign.StatusCode);
        var engineerAfterRefresh = await client.GetFromJsonAsync<JsonElement>($"/api/users/{engineerId}");
        Assert.False(engineerAfterRefresh.GetProperty("isActive").GetBoolean());
    }
}
