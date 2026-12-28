using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.IntegrationTests;

public sealed class RoleAuthorizationTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    [Fact]
    public async Task RequesterCanCreateAndRefreshOwnIncidentVisibleInManagerUnassignedQueue()
    {
        var (requester, requesterClient) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (_, managerClient) = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var suffix = Guid.NewGuid().ToString("N");

        async Task<JsonDocument> CreateIncidentAsync(string title)
        {
            var response = await requesterClient.PostAsJsonAsync("/api/incidents", new
            {
                title,
                description = "Employee-created workflow verification incident.",
                category = "Application",
                priority = (int)IncidentPriority.P3Medium,
                teamId = (Guid?)null
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }

        using var first = await CreateIncidentAsync($"Phase 2 workflow {suffix} A");
        using var second = await CreateIncidentAsync($"Phase 2 workflow {suffix} B");
        var firstIncident = first.RootElement;
        var secondIncident = second.RootElement;
        var firstId = firstIncident.GetProperty("id").GetGuid();
        var ticketNumber = firstIncident.GetProperty("ticketNumber").GetString();

        Assert.Equal(requester.Id, firstIncident.GetProperty("createdByUserId").GetString());
        Assert.Equal((int)IncidentStatus.New, firstIncident.GetProperty("status").GetInt32());
        Assert.NotEqual(ticketNumber, secondIncident.GetProperty("ticketNumber").GetString());

        var refreshedList = await requesterClient.GetFromJsonAsync<JsonDocument>(
            "/api/incidents?status=all&page=1&pageSize=100");
        Assert.NotNull(refreshedList);
        using (refreshedList)
        {
            Assert.Contains(refreshedList.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("id").GetGuid() == firstId);
        }

        var details = await requesterClient.GetAsync($"/api/incidents/{firstId}");
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        using var detailsJson = JsonDocument.Parse(await details.Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.New, detailsJson.RootElement.GetProperty("status").GetInt32());

        var managerList = await managerClient.GetFromJsonAsync<JsonDocument>(
            "/api/incidents?status=all&page=1&pageSize=100");
        Assert.NotNull(managerList);
        using (managerList)
        {
            var managerIncident = Assert.Single(managerList.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("id").GetGuid() == firstId);
            Assert.Equal(JsonValueKind.Null, managerIncident.GetProperty("assignedToUserId").ValueKind);
            Assert.Equal(JsonValueKind.Null, managerIncident.GetProperty("teamId").ValueKind);
        }
    }

    [Fact]
    public async Task Requester_OnlySeesOwnIncidentsAndPublicComments()
    {
        var (requester, client) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (otherUser, _) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var own = await SaveIncidentAsync(requester.Id, "Requester own incident");
        var other = await SaveIncidentAsync(otherUser.Id, "Another requester incident");
        await SaveCommentAsync(own.Id, requester.Id, "Public update", false);
        await SaveCommentAsync(own.Id, requester.Id, "Internal note", true);

        var list = await client.GetFromJsonAsync<PagedResult<IncidentListItem>>("/api/incidents?status=all&pageSize=100");
        Assert.NotNull(list);
        Assert.Contains(list.Items, item => item.Id == own.Id);
        Assert.DoesNotContain(list.Items, item => item.Id == other.Id);

        var ownResponse = await client.GetAsync($"/api/incidents/{own.Id}");
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        using var ownJson = JsonDocument.Parse(await ownResponse.Content.ReadAsStringAsync());
        var comments = ownJson.RootElement.GetProperty("comments").EnumerateArray().ToArray();
        Assert.Single(comments);
        Assert.Equal("Public update", comments[0].GetProperty("body").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/incidents/{other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/incidents/{other.Id}/comments", new { body = "not mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync($"/api/incidents/{own.Id}/status", new { status = (int)IncidentStatus.InProgress })).StatusCode);
    }

    [Fact]
    public async Task SupportEngineer_IsScopedToAssignedOrTeamIncidentsAndCannotCloseOrChangePriority()
    {
        var (engineer, client) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var teamId = Guid.NewGuid();
        var assigned = await SaveIncidentAsync("requester-for-test", "Assigned incident", teamId, engineer.Id, IncidentStatus.Resolved);
        var unassigned = await SaveIncidentAsync("requester-for-test", "Unassigned incident");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/incidents/{assigned.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/incidents/{unassigned.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/incidents/{unassigned.Id}/resolve",
                new { resolutionSummary = "This engineer does not own the incident." })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync($"/api/incidents/{assigned.Id}/priority", (int)IncidentPriority.P1Critical)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync($"/api/incidents/{assigned.Id}/status", new { status = (int)IncidentStatus.Closed })).StatusCode);
    }

    [Fact]
    public async Task IncidentManager_CanOperateIncidentsButCannotManageRolesOrGlobalSlaPolicies()
    {
        var (manager, client) = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var (_, engineerClient) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var engineerId = await GetAuthenticatedUserIdAsync(engineerClient);
        var incident = await SaveIncidentAsync("requester-for-test", "Manager workflow incident");

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync($"/api/users/{engineerId}/role", ApplicationRoles.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/sla/policies", new { priority = 5, name = "Restricted", responseMinutes = 10, resolutionMinutes = 20 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PatchAsJsonAsync($"/api/incidents/{incident.Id}/priority", (int)IncidentPriority.P2High)).StatusCode);
    }

    [Fact]
    public async Task ManagerAssignment_IsPersistedAndVisibleToRequesterAndAssignedEngineer()
    {
        var (_, requesterClient) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (manager, managerClient) = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var (_, adminClient) = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var (engineer, engineerClient) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var (otherEngineer, _) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var suffix = Guid.NewGuid().ToString("N");

        var teamResponse = await adminClient.PostAsJsonAsync("/api/teams", new
        {
            name = $"Assignment workflow {suffix}",
            description = "Assignment authorization integration test",
            teamLeadUserId = manager.Id,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{team.Id}/members", new { userId = engineer.Id })).StatusCode);

        var createIncident = await requesterClient.PostAsJsonAsync("/api/incidents", new
        {
            title = $"Manager assignment {suffix}",
            description = "Verify assignment persistence and role-scoped visibility.",
            category = "Application",
            priority = (int)IncidentPriority.P3Medium,
            teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, createIncident.StatusCode);
        using var createdJson = JsonDocument.Parse(await createIncident.Content.ReadAsStringAsync());
        var incidentId = createdJson.RootElement.GetProperty("id").GetGuid();
        const string instructions = "Review the application logs before restarting the service.";

        var assignment = new
        {
            engineerUserId = engineer.Id,
            teamId = team.Id,
            assignmentInstructions = instructions
        };
        var assignmentResponse = await managerClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", assignment);
        Assert.Equal(HttpStatusCode.OK, assignmentResponse.StatusCode);
        using var assignedIncident = JsonDocument.Parse(await assignmentResponse.Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.Assigned, assignedIncident.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.OK,
            (await managerClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", assignment)).StatusCode);

        var invalidAssignment = await managerClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            engineerUserId = otherEngineer.Id,
            teamId = team.Id
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidAssignment.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await requesterClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", assignment)).StatusCode);

        using var managerDetails = JsonDocument.Parse(await (await managerClient.GetAsync(
            $"/api/incidents/{incidentId}")).Content.ReadAsStringAsync());
        Assert.Equal("Application", managerDetails.RootElement.GetProperty("category").GetString());
        Assert.Equal("Verify assignment persistence and role-scoped visibility.",
            managerDetails.RootElement.GetProperty("description").GetString());
        Assert.NotEqual(JsonValueKind.Null, managerDetails.RootElement.GetProperty("sla").ValueKind);

        using var current = JsonDocument.Parse(await (await managerClient.GetAsync(
            $"/api/incidents/{incidentId}/assignments/current")).Content.ReadAsStringAsync());
        Assert.Equal(instructions, current.RootElement.GetProperty("assignmentInstructions").GetString());
        Assert.Equal(engineer.Id, current.RootElement.GetProperty("assignedToUserId").GetString());
        using var history = JsonDocument.Parse(await (await managerClient.GetAsync(
            $"/api/incidents/{incidentId}/assignments")).Content.ReadAsStringAsync());
        Assert.Single(history.RootElement.EnumerateArray());

        using var requesterDetails = JsonDocument.Parse(await (await requesterClient.GetAsync(
            $"/api/incidents/{incidentId}")).Content.ReadAsStringAsync());
        Assert.Equal(team.Name, requesterDetails.RootElement.GetProperty("teamName").GetString());
        Assert.Equal(engineer.DisplayName, requesterDetails.RootElement.GetProperty("assignedToDisplayName").GetString());
        using var requesterAssignment = JsonDocument.Parse(await (await requesterClient.GetAsync(
            $"/api/incidents/{incidentId}/assignments/current")).Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null,
            requesterAssignment.RootElement.GetProperty("assignmentInstructions").ValueKind);

        using var engineerIncidents = JsonDocument.Parse(await (await engineerClient.GetAsync(
            "/api/incidents?status=all&page=1&pageSize=100")).Content.ReadAsStringAsync());
        Assert.Contains(engineerIncidents.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == incidentId &&
                    item.GetProperty("assignedToUserId").GetString() == engineer.Id);
    }

    [Fact]
    public async Task AssignedEngineer_CanWorkCommentAndResolveWithRequesterVisibleSummary()
    {
        var (_, requesterClient) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (manager, managerClient) = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var (_, adminClient) = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var (engineer, engineerClient) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var suffix = Guid.NewGuid().ToString("N");

        var teamResponse = await adminClient.PostAsJsonAsync("/api/teams", new
        {
            name = $"Engineer handling {suffix}",
            description = "Phase 4 workflow test",
            teamLeadUserId = manager.Id,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{team.Id}/members", new { userId = engineer.Id })).StatusCode);

        var incidentResponse = await requesterClient.PostAsJsonAsync("/api/incidents", new
        {
            title = $"Engineer handling {suffix}",
            description = "An employee-created issue for the Phase 4 workflow test.",
            category = "Application",
            priority = (int)IncidentPriority.P3Medium,
            teamId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, incidentResponse.StatusCode);
        using var created = JsonDocument.Parse(await incidentResponse.Content.ReadAsStringAsync());
        var incidentId = created.RootElement.GetProperty("id").GetGuid();

        var assignment = await managerClient.PatchAsJsonAsync($"/api/incidents/{incidentId}/assign", new
        {
            engineerUserId = engineer.Id,
            teamId = team.Id
        });
        Assert.Equal(HttpStatusCode.OK, assignment.StatusCode);

        var startWork = await engineerClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentId}/status", new { status = (int)IncidentStatus.InProgress });
        Assert.Equal(HttpStatusCode.OK, startWork.StatusCode);

        const string internalNote = "Internal diagnostic: the token cache was stale.";
        const string publicComment = "We identified the issue and are applying a fix.";
        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/comments", new { body = internalNote, isInternal = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/comments", new { body = publicComment, isInternal = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requesterClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/comments", new { body = "Employee internal note", isInternal = true })).StatusCode);

        var taskResponse = await engineerClient.PostAsJsonAsync("/api/engineer/tasks", new
        {
            incidentId,
            title = "Verify authentication recovery",
            dueAtUtc = (DateTime?)null
        });
        Assert.Equal(HttpStatusCode.OK, taskResponse.StatusCode);
        using var task = JsonDocument.Parse(await taskResponse.Content.ReadAsStringAsync());
        var taskId = task.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await engineerClient.PatchAsJsonAsync(
            $"/api/engineer/tasks/{taskId}/complete", new { isCompleted = true })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/resolve", new { resolutionSummary = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await engineerClient.PatchAsJsonAsync(
            $"/api/incidents/{incidentId}/status", new { status = (int)IncidentStatus.Resolved })).StatusCode);

        const string resolutionSummary = "The token cache was refreshed and login was verified successfully.";
        var resolve = await engineerClient.PostAsJsonAsync(
            $"/api/incidents/{incidentId}/resolve", new { resolutionSummary });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);

        using var engineerDetails = JsonDocument.Parse(await (await engineerClient.GetAsync(
            $"/api/incidents/{incidentId}")).Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.Resolved, engineerDetails.RootElement.GetProperty("status").GetInt32());
        Assert.Contains(engineerDetails.RootElement.GetProperty("comments").EnumerateArray(),
            comment => comment.GetProperty("body").GetString() == internalNote);

        using var requesterDetails = JsonDocument.Parse(await (await requesterClient.GetAsync(
            $"/api/incidents/{incidentId}")).Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.Resolved, requesterDetails.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(resolutionSummary, requesterDetails.RootElement.GetProperty("resolutionSummary").GetString());
        Assert.NotEqual(JsonValueKind.Null, requesterDetails.RootElement.GetProperty("resolvedAtUtc").ValueKind);
        var requesterComments = requesterDetails.RootElement.GetProperty("comments").EnumerateArray().ToArray();
        Assert.Contains(requesterComments, comment => comment.GetProperty("body").GetString() == publicComment);
        Assert.DoesNotContain(requesterComments, comment => comment.GetProperty("body").GetString() == internalNote);

        using var managerDetails = JsonDocument.Parse(await (await managerClient.GetAsync(
            $"/api/incidents/{incidentId}")).Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.Resolved, managerDetails.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(resolutionSummary, managerDetails.RootElement.GetProperty("resolutionSummary").GetString());

        using var tasks = JsonDocument.Parse(await (await engineerClient.GetAsync("/api/engineer/tasks")).Content.ReadAsStringAsync());
        var completedTask = Assert.Single(tasks.RootElement.EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == taskId);
        Assert.True(completedTask.GetProperty("isCompleted").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, completedTask.GetProperty("completedAtUtc").ValueKind);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var persistedIncident = await db.Incidents.SingleAsync(item => item.Id == incidentId);
        Assert.Equal(resolutionSummary, persistedIncident.ResolutionSummary);
        Assert.NotNull(persistedIncident.ResolvedAtUtc);
        // One row per incident, with the same status as the incident.
        var history = Assert.Single(await db.IncidentHistory.Where(item => item.IncidentId == incidentId).ToListAsync());
        Assert.Equal(persistedIncident.Status, history.Status);
        Assert.Equal("Created", history.Steps[0].Action);
        Assert.Contains(history.Steps, item => item.NewValue == IncidentStatus.InProgress.ToString());
        Assert.Contains(history.Steps, item => item.NewValue == IncidentStatus.Resolved.ToString());
        Assert.Contains(history.Steps,
            item => item.Action == "Public comment added" && item.Details == "A public comment was added.");
    }

    [Fact]
    public async Task Breach_list_has_only_readable_incidents_without_internal_fields()
    {
        var (requester, client) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var own = await SaveIncidentAsync(requester.Id, "Overdue ticket");
        var other = await SaveIncidentAsync("someone-else", "Overdue ticket of another person");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            (await db.Incidents.SingleAsync(item => item.Id == own.Id)).RootCause = "Internal root cause";
            var policy = await db.SlaPolicies.FirstAsync();
            foreach (var id in new[] { own.Id, other.Id })
                db.IncidentSlas.Add(new IncidentSla { IncidentId = id, SlaPolicyId = policy.Id, ResponseBreached = true });
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/sla/breaches");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains(own.TicketNumber, text);
        Assert.DoesNotContain(other.TicketNumber, text);
        Assert.DoesNotContain("Internal root cause", text);
    }

    [Fact]
    public async Task RequesterCanConfirmResolutionAndReopenIncidentForManagerReassignment()
    {
        var (requester, requesterClient) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (_, otherRequesterClient) = await CreateRoleClientAsync(ApplicationRoles.Requester);
        var (manager, managerClient) = await CreateRoleClientAsync(ApplicationRoles.IncidentManager);
        var (_, adminClient) = await CreateRoleClientAsync(ApplicationRoles.Admin);
        var (engineer, engineerClient) = await CreateRoleClientAsync(ApplicationRoles.SupportEngineer);
        var suffix = Guid.NewGuid().ToString("N");

        var teamResponse = await adminClient.PostAsJsonAsync("/api/teams", new
        {
            name = $"Requester follow-up {suffix}",
            description = "Phase 5 workflow test",
            teamLeadUserId = manager.Id,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, teamResponse.StatusCode);
        var team = await teamResponse.Content.ReadFromJsonAsync<TeamResponse>();
        Assert.NotNull(team);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
            $"/api/teams/{team.Id}/members", new { userId = engineer.Id })).StatusCode);

        async Task<Guid> CreateResolvedIncidentAsync(string title)
        {
            var createResponse = await requesterClient.PostAsJsonAsync("/api/incidents", new
            {
                title,
                description = "Incident for Phase 5 requester resolution workflow.",
                category = "Application",
                priority = (int)IncidentPriority.P3Medium,
                teamId = (Guid?)null
            });
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
            var incidentId = created.RootElement.GetProperty("id").GetGuid();

            Assert.Equal(HttpStatusCode.OK, (await managerClient.PatchAsJsonAsync(
                $"/api/incidents/{incidentId}/assign", new { engineerUserId = engineer.Id, teamId = team.Id })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await engineerClient.PatchAsJsonAsync(
                $"/api/incidents/{incidentId}/status", new { status = (int)IncidentStatus.InProgress })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await engineerClient.PostAsJsonAsync(
                $"/api/incidents/{incidentId}/resolve",
                new { resolutionSummary = "The service was restored and verified." })).StatusCode);
            return incidentId;
        }

        var confirmedIncidentId = await CreateResolvedIncidentAsync($"Phase 5 confirm {suffix}");
        Assert.Equal(HttpStatusCode.Forbidden, (await requesterClient.PatchAsJsonAsync(
            $"/api/incidents/{confirmedIncidentId}/status",
            new { status = (int)IncidentStatus.Resolved, resolutionSummary = "Employee cannot resolve directly." })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requesterClient.PostAsJsonAsync(
            $"/api/incidents/{confirmedIncidentId}/resolve",
            new { resolutionSummary = "Employee cannot resolve directly." })).StatusCode);

        var confirmResponse = await requesterClient.PostAsync(
            $"/api/incidents/{confirmedIncidentId}/confirm-resolution", null);
        Assert.Equal(HttpStatusCode.OK, confirmResponse.StatusCode);
        using (var confirmed = JsonDocument.Parse(await confirmResponse.Content.ReadAsStringAsync()))
            Assert.Equal((int)IncidentStatus.Closed, confirmed.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await requesterClient.PostAsync(
            $"/api/incidents/{confirmedIncidentId}/confirm-resolution", null)).StatusCode);

        var reopenedIncidentId = await CreateResolvedIncidentAsync($"Phase 5 reopen {suffix}");
        Assert.Equal(HttpStatusCode.Forbidden, (await otherRequesterClient.PostAsync(
            $"/api/incidents/{reopenedIncidentId}/reopen", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await requesterClient.PostAsync(
            $"/api/incidents/{reopenedIncidentId}/reopen", null)).StatusCode);

        using var reopened = JsonDocument.Parse(await (await requesterClient.GetAsync(
            $"/api/incidents/{reopenedIncidentId}")).Content.ReadAsStringAsync());
        Assert.Equal((int)IncidentStatus.Reopened, reopened.RootElement.GetProperty("status").GetInt32());
        Assert.Null(reopened.RootElement.GetProperty("assignedToUserId").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await requesterClient.PostAsync(
            $"/api/incidents/{reopenedIncidentId}/reopen", null)).StatusCode);

        using var managerIncidents = JsonDocument.Parse(await (await managerClient.GetAsync(
            "/api/incidents?status=all&page=1&pageSize=100")).Content.ReadAsStringAsync());
        Assert.Contains(managerIncidents.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == reopenedIncidentId &&
                    item.GetProperty("status").GetInt32() == (int)IncidentStatus.Reopened &&
                    item.GetProperty("assignedToUserId").ValueKind == JsonValueKind.Null);

        Assert.Equal(HttpStatusCode.NoContent, (await requesterClient.GetAsync(
            $"/api/incidents/{reopenedIncidentId}/assignments/current")).StatusCode);

        var reassignResponse = await managerClient.PatchAsJsonAsync(
            $"/api/incidents/{reopenedIncidentId}/assign", new { engineerUserId = engineer.Id, teamId = team.Id });
        Assert.Equal(HttpStatusCode.OK, reassignResponse.StatusCode);
        using (var reassigned = JsonDocument.Parse(await reassignResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal((int)IncidentStatus.Assigned, reassigned.RootElement.GetProperty("status").GetInt32());
            Assert.Equal(engineer.Id, reassigned.RootElement.GetProperty("assignedToUserId").GetString());
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var assignments = await db.IncidentAssignments.Where(item => item.IncidentId == reopenedIncidentId)
            .OrderBy(item => item.AssignedAtUtc).ToListAsync();
        Assert.Equal(2, assignments.Count);
        Assert.False(assignments[0].IsCurrent);
        Assert.True(assignments[1].IsCurrent);
        var historyRow = Assert.Single(await db.IncidentHistory.Where(item => item.IncidentId == reopenedIncidentId).ToListAsync());
        Assert.Equal(IncidentStatus.Assigned, historyRow.Status);
        var history = historyRow.Steps;
        Assert.Contains(history, item => item.Action == "Reopened" &&
                                         item.OldValue == IncidentStatus.Resolved.ToString() &&
                                         item.NewValue == IncidentStatus.Reopened.ToString());
        Assert.Contains(history, item => item.Action == "Assigned");
        var confirmedHistory = Assert.Single(await db.IncidentHistory.Where(item => item.IncidentId == confirmedIncidentId).ToListAsync());
        Assert.Equal(IncidentStatus.Closed, confirmedHistory.Status);
        Assert.Contains(confirmedHistory.Steps,
            item => item.Action == "Resolution confirmed" &&
                    item.OldValue == IncidentStatus.Resolved.ToString() &&
                    item.NewValue == IncidentStatus.Closed.ToString());
    }

    private async Task<(ApplicationUser User, HttpClient Client)> CreateRoleClientAsync(string role)
    {
        var email = $"rbac-{Guid.NewGuid():N}@resolveit.local";
        ApplicationUser user;
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            user = new ApplicationUser { UserName = email, Email = email, DisplayName = role + " test", EmailConfirmed = true };
            var create = await manager.CreateAsync(user, "RbacTest123!");
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(error => error.Description)));
            var addRole = await manager.AddToRoleAsync(user, role);
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(error => error.Description)));
        }

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "RbacTest123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(payload);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return (user, client);
    }

    private async Task<Incident> SaveIncidentAsync(string ownerId, string title, Guid? teamId = null,
        string? assignedTo = null, IncidentStatus status = IncidentStatus.New)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = new Incident
        {
            TicketNumber = $"INC-RBAC-{Guid.NewGuid():N}", Title = title, Description = "Access control test incident",
            Category = "Application", Priority = IncidentPriority.P3Medium, Status = status,
            CreatedByUserId = ownerId, AssignedToUserId = assignedTo, TeamId = teamId
        };
        db.Incidents.Add(incident);
        await db.SaveChangesAsync();
        return incident;
    }

    private async Task SaveCommentAsync(Guid incidentId, string authorId, string body, bool internalNote)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        db.IncidentComments.Add(new IncidentComment { IncidentId = incidentId, AuthorUserId = authorId, Body = body, IsInternal = internalNote });
        await db.SaveChangesAsync();
    }

    private static async Task<string> GetAuthenticatedUserIdAsync(HttpClient client)
    {
        var response = await client.GetFromJsonAsync<UserProfileResponse>("/api/auth/me");
        return response!.Id;
    }

    private sealed record LoginResponse(string AccessToken);
    private sealed record IncidentListItem(Guid Id, string TicketNumber);
    private sealed record TeamResponse(Guid Id, string Name);
}
