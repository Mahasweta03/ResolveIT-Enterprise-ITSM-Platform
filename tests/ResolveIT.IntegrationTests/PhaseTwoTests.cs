using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using Xunit;

namespace ResolveIT.IntegrationTests;

public sealed class PhaseTwoTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    [Fact]
    public async Task TeamsAndJobCategories_AreSeededAndMembershipCanBeManagedWithoutRoles()
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@resolveit.local",
            password = "ResolveIT_Test_Admin_123!"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var teams = await client.GetFromJsonAsync<List<TeamResponse>>("/api/teams");
        Assert.NotNull(teams);
        Assert.Contains(teams, team => team.Name == "Application Support");
        Assert.Contains(teams, team => team.Name == "Security Support");

        var createTeam = await client.PostAsJsonAsync("/api/teams", new
        {
            name = $"Phase 2 Team {Guid.NewGuid():N}", description = "Team endpoint test", isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, createTeam.StatusCode);
        var team = await createTeam.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);

        var email = $"phase2-{Guid.NewGuid():N}@resolveit.local";
        var provisioned = await client.PostAsJsonAsync("/api/users", new
        {
            displayName = "Phase 2 User", email, role = "Support Engineer", teamId = team.Id,
            onboardingMethod = "temporaryPassword", activateImmediately = true
        });
        Assert.Equal(HttpStatusCode.Created, provisioned.StatusCode);
        var user = await provisioned.Content.ReadFromJsonAsync<UserResponse>();
        Assert.NotNull(user);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/teams/{team.Id}/members/{user.Id}")).StatusCode);
        var add = await client.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = user.Id });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = user.Id })).StatusCode);
        var members = await client.GetFromJsonAsync<List<MemberResponse>>($"/api/teams/{team.Id}/members");
        Assert.NotNull(members);
        Assert.Contains(members, member => member.Id == user.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/teams/{team.Id}/members/{user.Id}")).StatusCode);

        var jobCategories = await client.GetFromJsonAsync<List<JobCategoryResponse>>("/api/job-categories");
        Assert.NotNull(jobCategories);
        Assert.Contains(jobCategories, category => category.CategoryName == "Database Administration");
        var createJobCategory = await client.PostAsJsonAsync("/api/job-categories", new
        {
            categoryName = $"Phase 2 Job {Guid.NewGuid():N}", description = "Job category endpoint test", isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, createJobCategory.StatusCode);
    }

    [Fact]
    public async Task Assignment_ReassignmentAndUnassignment_PreserveHistoryAndSynchronizeIncident()
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@resolveit.local",
            password = "ResolveIT_Test_Admin_123!"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var suffix = Guid.NewGuid().ToString("N");
        var (owner, engineerOne, engineerTwo) = await CreateUsersAsync(suffix);
        var teamResponse = await client.PostAsJsonAsync("/api/teams", new
        {
            name = $"Assignment Team {suffix}", description = "Assignment test", isActive = true
        });
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = engineerOne.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = engineerTwo.Id })).StatusCode);

        var incidentId = await CreateIncidentAsync(owner.Id, suffix);
        var assignOne = await client.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            engineerUserId = engineerOne.Id, assignedByUserId = owner.Id, teamId = team.Id
        });
        Assert.Equal(HttpStatusCode.OK, assignOne.StatusCode);
        var assignTwo = await client.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            engineerUserId = engineerTwo.Id, assignedByUserId = owner.Id, teamId = team.Id
        });
        Assert.Equal(HttpStatusCode.OK, assignTwo.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            var incident = await db.Incidents.SingleAsync(item => item.Id == incidentId);
            Assert.Equal(engineerTwo.Id, incident.AssignedToUserId);
            Assert.Equal(team.Id, incident.TeamId);
            var assignments = await db.IncidentAssignments.Where(item => item.IncidentId == incidentId)
                .OrderBy(item => item.AssignedAtUtc).ToListAsync();
            Assert.Equal(2, assignments.Count);
            Assert.False(assignments[0].IsCurrent);
            Assert.True(assignments[1].IsCurrent);
        }

        var unassign = await client.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            assignedByUserId = owner.Id, engineerUserId = (string?)null, teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.OK, unassign.StatusCode);
        var current = await client.GetFromJsonAsync<AssignmentResponse>($"/api/incidents/{incidentId}/assignments/current");
        Assert.NotNull(current);
        Assert.Null(current.AssignedToUserId);
        Assert.Null(current.TeamId);
        Assert.True(current.IsCurrent);

        var history = await client.GetFromJsonAsync<List<AssignmentResponse>>($"/api/incidents/{incidentId}/assignments");
        Assert.NotNull(history);
        Assert.Equal(3, history.Count);
        Assert.Single(history, item => item.IsCurrent);
    }

    private async Task<(ApplicationUser Owner, ApplicationUser EngineerOne, ApplicationUser EngineerTwo)> CreateUsersAsync(string suffix)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var created = new List<ApplicationUser>();
        foreach (var name in new[] { "owner", "engineer-one", "engineer-two" })
        {
            var email = $"{name}-{suffix}@resolveit.local";
            var user = new ApplicationUser { UserName = email, Email = email, DisplayName = name, EmailConfirmed = true };
            var result = await users.CreateAsync(user, "PhaseTwoTest123!");
            Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Description)));
            var role = name == "owner" ? "Requester" : "SupportEngineer";
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            created.Add(user);
        }
        return (created[0], created[1], created[2]);
    }

    private async Task<Guid> CreateIncidentAsync(string ownerId, string suffix)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = new Incident
        {
            TicketNumber = $"INC-P2-{suffix}", Title = "Assignment test", Description = "Testing assignment history",
            CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000001"), Category = "Application",
            Priority = IncidentPriority.P3Medium, Status = IncidentStatus.New, CreatedByUserId = ownerId,
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.Incidents.Add(incident);
        await db.SaveChangesAsync();
        return incident.Id;
    }

    private sealed record TeamResponse(Guid Id, string Name);
    private sealed record UserResponse(string Id, string DisplayName, string Email);
    private sealed record MemberResponse(string Id, string DisplayName, string? Email, bool IsActive, DateTime? JoinedAtUtc);
    private sealed record JobCategoryResponse(Guid JobCategoryId, string CategoryName, string? Description, bool IsActive);
    private sealed record AssignmentResponse(Guid AssignmentId, Guid IncidentId, string? AssignedToUserId,
        string AssignedByUserId, Guid? TeamId, DateTime AssignedAtUtc, bool IsCurrent);
}
