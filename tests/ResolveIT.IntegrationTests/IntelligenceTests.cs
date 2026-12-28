using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api.Services;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.IntegrationTests;

/// <summary>Two teams have the same problem in different applications, so any leak changes a count or shows a foreign name.</summary>
public sealed class IntelligenceTests : IDisposable
{
    private const string Url = "/api/ai/intelligence", Error = "SqlException: Timeout expired while waiting for a connection from the pool";
    private static readonly Guid Category = Guid.Parse("10000000-0000-0000-0000-000000000003");
    private readonly KnowledgeBaseTests.FakeAi _ai = new();
    private readonly TestApplicationFactory _root = new();
    private readonly WebApplicationFactory<Program> _factory;
    private Guid _foreignTeam;

    public IntelligenceTests() => _factory = _root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.Remove(services.Single(service => service.ImplementationType == typeof(KnowledgeProcessingWorker)));
        services.AddSingleton<IAiServiceClient>(_ai);
    }));

    public void Dispose() { _factory.Dispose(); _root.Dispose(); }

    [Fact]
    public async Task Engineer_metrics_contain_only_their_own_team()
    {
        var clients = await SeedAsync();
        var text = await clients["Support Engineer"].GetStringAsync(Url);
        foreach (var foreign in new[] { "Foreign", "hunter2", "Unowned" }) Assert.DoesNotContain(foreign, text);
        var data = JsonDocument.Parse(text).RootElement;
        var totals = data.GetProperty("totals");
        Assert.Equal((4, 1, 1, 3), (Int(totals, "incidents"), Int(totals, "previous"), Int(totals, "open"), Int(totals, "finished")));
        Assert.Equal(4, totals.GetProperty("averageResolutionHours").GetDouble()); // 2, 4 and 6 hours.
        Assert.Equal((13, 4), (data.GetProperty("trend").GetArrayLength(), data.GetProperty("trend").EnumerateArray().Sum(point => Int(point, "count"))));
        Assert.Equal([("P1 Critical", 1), ("P2 High", 3)], Pairs(data, "priorities"));
        Assert.Equal([("Network", 4)], Pairs(data, "categories"));
        var application = data.GetProperty("applications")[0];
        Assert.Equal(("Shop", 3, 1, 0, 3), (application.GetProperty("name").GetString(), Int(application, "count"), Int(application, "previous"), Int(application, "open"), Int(application, "highPriority")));
        Assert.Equal(("Shop", 3), (data.GetProperty("hotspots")[0].GetProperty("application").GetString(), Int(data.GetProperty("hotspots")[0], "count")));

        var pattern = Assert.Single(data.GetProperty("patterns").EnumerateArray());
        Assert.Equal((3, 3), (Int(pattern, "count"), pattern.GetProperty("incidents").GetArrayLength()));
        Assert.False(pattern.GetProperty("hasProblemRecord").GetBoolean()); // The problem is shared with managers only.
        Assert.Equal(3, Int(Assert.Single(data.GetProperty("rootCauses").EnumerateArray()), "count"));
        Assert.Equal(3, Int(Assert.Single(data.GetProperty("errors").EnumerateArray()), "count"));
        Assert.Contains("Counted the open sessions", data.GetProperty("methods")[0].GetProperty("text").GetString());
        // The newest one was reopened once, so an older solution is shown.
        Assert.Equal("Shop 2", data.GetProperty("resolutions")[0].GetProperty("incident").GetProperty("ticketNumber").GetString());
        Assert.Equal((0, 1), (Int(data.GetProperty("gaps"), "withoutRootCause"), Int(data.GetProperty("gaps"), "patternsWithoutProblem")));
        Assert.Equal("Mine", Assert.Single(data.GetProperty("teams").EnumerateArray()).GetProperty("name").GetString());

        // Asking for the other team gives nothing, and does not say that it exists.
        var other = await clients["Support Engineer"].GetFromJsonAsync<JsonElement>($"{Url}?teamId={_foreignTeam}");
        Assert.Equal((0, 0), (Int(other.GetProperty("totals"), "incidents"), Int(other.GetProperty("totals"), "previous")));
        Assert.Empty(other.GetProperty("applications").EnumerateArray());
    }

    [Fact]
    public async Task Managers_and_admins_get_their_scope_and_others_get_nothing()
    {
        var clients = await SeedAsync();
        var manager = await clients["Manager"].GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal(5, Int(manager.GetProperty("totals"), "incidents")); // Their team, and the one that nobody owns.
        Assert.DoesNotContain("Foreign", manager.ToString());
        Assert.True(manager.GetProperty("patterns")[0].GetProperty("hasProblemRecord").GetBoolean());
        var admin = await clients["Admin"].GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal((9, 7), (Int(admin.GetProperty("totals"), "incidents"), Int(admin.GetProperty("patterns")[0], "count")));
        Assert.Equal(4, Int((await clients["Admin"].GetFromJsonAsync<JsonElement>($"{Url}?teamId={_foreignTeam}")).GetProperty("totals"), "incidents"));

        using var anonymous = _factory.CreateClient();
        foreach (var (client, expected) in new[] { (clients["Employee"], HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
        {
            Assert.Equal(expected, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync(Url + "/summary", new { })).StatusCode);
        }
        Assert.Null(_ai.LastSummary);
        foreach (var weeks in new[] { 0, 53 }) Assert.Equal(HttpStatusCode.BadRequest, (await clients["Admin"].GetAsync($"{Url}?weeks={weeks}")).StatusCode);
    }

    [Fact]
    public async Task Summary_gets_only_authorized_metrics_and_redacted_sources()
    {
        var clients = await SeedAsync();
        _ai.Summarize = request =>
        {
            var total = request.Metrics.Single(item => item.Title == "Incidents");
            var source = request.Sources[0];
            return new("test-llm", [new("4 incidents.", [new(total.Id, total.Text)]), new("Invented.", [new("M99", "x")])], [], [],
                [new("Consider closing connections.", [new(source.Id, "Closed the leaked connections")])], [], 1);
        };
        var response = await clients["Support Engineer"].PostAsJsonAsync(Url + "/summary", new { weeks = 13, metrics = new[] { "999 incidents" } });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var sent = JsonSerializer.Serialize(_ai.LastSummary);
        foreach (var hidden in new[] { "Foreign", "hunter2", "Unowned", "999" }) Assert.DoesNotContain(hidden, sent);
        Assert.StartsWith("4 incidents created from ", _ai.LastSummary!.Metrics[0].Text);
        Assert.EndsWith("the number was 1.", _ai.LastSummary.Metrics[0].Text);
        Assert.Contains(_ai.LastSummary.Metrics, item => item.Text.StartsWith("Application Shop: 3 incidents, 0 open, 3 with priority P1 or P2"));
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal("4 incidents.", Assert.Single(body.GetProperty("patterns").EnumerateArray()).GetProperty("text").GetString());
        Assert.Equal(["Metric", "Incident"], body.GetProperty("sources").EnumerateArray().Select(item => item.GetProperty("type").GetString()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await clients["Support Engineer"].PostAsJsonAsync(Url + "/summary", new { teamId = _foreignTeam })).StatusCode);
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI account has no remaining credit.");
        var failed = await clients["Support Engineer"].PostAsJsonAsync(Url + "/summary", new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain("credit", await failed.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await clients["Support Engineer"].GetAsync(Url)).StatusCode); // The numbers need no AI.
    }

    [Fact]
    public void Text_groups_follow_a_fixed_rule()
    {
        string[] texts = ["Shop cannot connect to its database", "Portal cannot connect to its database", "Portal printer has no toner", "HTTP 500 on save", "HTTP 404 on save", "  ", "Cannot connect to database"];
        var groups = TextGrouper.Group(texts, text => text, 0.6, null, text => text.Split(' ')[0] is "Shop" or "Portal" ? text.Split(' ')[0] : null);
        Assert.Equal([3, 1, 1, 1], groups.Select(group => group.Count)); // Different codes stay apart. Empty text is left out.
    }

    private static int Int(JsonElement item, string name) => item.GetProperty(name).GetInt32();
    private static IEnumerable<(string, int)> Pairs(JsonElement data, string name) => data.GetProperty(name).EnumerateArray().Select(item => (item.GetProperty("name").GetString()!, Int(item, "count")));

    private async Task<Dictionary<string, HttpClient>> SeedAsync()
    {
        var clients = new Dictionary<string, HttpClient> { ["Admin"] = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!") };
        foreach (var role in new[] { "Employee", "Support Engineer", "Manager" })
        {
            var email = $"intel-{role.Replace(" ", "").ToLowerInvariant()}@resolveit.local";
            var response = await clients["Admin"].PostAsJsonAsync("/api/users", new { displayName = role, email, role, department = "Operations",
                onboardingMethod = "temporaryPassword", activateImmediately = true, teamId = role == "Support Engineer" ? "11111111-1111-1111-1111-111111111111" : null });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            clients[role] = await SignInAsync(email, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("temporaryPassword").GetString()!);
        }
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var engineer = await db.Users.SingleAsync(user => user.Email == "intel-supportengineer@resolveit.local");
        var manager = await db.Users.SingleAsync(user => user.Email == "intel-manager@resolveit.local");
        Team mine = new() { Name = "Mine", TeamLeadUserId = manager.Id }, foreign = new() { Name = "Foreign team" };
        db.AddRange(mine, foreign);
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(member => member.UserId == engineer.Id));
        engineer.TeamId = mine.Id;
        _foreignTeam = foreign.Id;

        var now = DateTime.UtcNow;
        for (var i = 1; i <= 3; i++) Add($"Shop {i}", mine.Id, "Shop", i, 2 * i);
        Add("Shop before", mine.Id, "Shop", 100, 1);
        var open = Add("Mail open", mine.Id, "Mail", 1, null);
        (open.Title, open.ErrorMessage, open.Priority) = ("Mailbox is full", null, IncidentPriority.P1Critical);
        for (var i = 1; i <= 4; i++) Add($"Foreign {i}", foreign.Id, "Foreign app", i, 50, i == 1 ? engineer.Id : null); // One is assigned to the engineer.
        var unowned = Add("Unowned 1", null, "Unowned app", 1, null);
        (unowned.Title, unowned.ErrorMessage) = ("Unowned printer jam", null);
        var first = db.ChangeTracker.Entries<Incident>().Single(entry => entry.Entity.TicketNumber == "Shop 1").Entity;
        first.History.Add(new() { ActorUserId = "x", Action = "Reopened", CreatedAtUtc = now });
        var problem = new ProblemRecord { Title = "Pool", Description = "D", RootCause = "Leak", Status = ProblemStatus.KnownError, IsApproved = true };
        problem.IncidentLinks.Add(new() { Incident = first });
        db.Add(problem);
        await db.SaveChangesAsync();
        return clients;

        Incident Add(string ticket, Guid? team, string application, int daysAgo, int? hours, string? assignee = null)
        {
            var created = now.AddDays(-daysAgo);
            var incident = new Incident
            {
                TicketNumber = ticket, Title = $"{application} runs out of database connections", Description = "D", CategoryId = Category, Category = "Network", Application = application,
                Priority = IncidentPriority.P2High, TeamId = team, AssignedToUserId = assignee, CreatedByUserId = "x", ErrorMessage = Error, CreatedAtUtc = created, UpdatedAtUtc = created,
                Status = hours is null ? IncidentStatus.InProgress : IncidentStatus.Resolved, ResolvedAtUtc = hours is null ? null : created.AddHours(hours.Value)
            };
            if (hours is not null)
                (incident.RootCause, incident.TroubleshootingSteps, incident.ResolutionSummary) = ("A cancelled export did not close its connection.",
                    $"1. Counted the open sessions.\n2. Checked step {ticket}", "Closed the leaked connections. password: hunter2");
            db.Add(incident);
            return incident;
        }
    }

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).EnsureSuccessStatusCode();
        return client;
    }
}
