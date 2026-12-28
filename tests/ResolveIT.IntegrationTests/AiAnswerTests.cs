using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api.Services;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Demo;
using ResolveIT.Infrastructure.Knowledge;

namespace ResolveIT.IntegrationTests;

/// <summary>
/// The fake index ignores every permission filter and returns all vectors, like an index that is out of date or was tampered with.
/// So these tests prove that SQL Server access rules decide what reaches the language model.
/// </summary>
public sealed partial class AiAnswerTests : IClassFixture<TestApplicationFactory>, IAsyncLifetime
{
    private const string Url = "/api/ai/ask";
    private static readonly Guid Category = Guid.Parse("10000000-0000-0000-0000-000000000003");
    private readonly KnowledgeBaseTests.FakeAi _ai = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];
    private HttpClient _admin = null!, _employee = null!, _engineer = null!, _manager = null!;

    public AiAnswerTests(TestApplicationFactory factory) => _factory = factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.Remove(services.Single(service => service.ImplementationType == typeof(KnowledgeProcessingWorker)));
            services.AddSingleton<IAiServiceClient>(_ai);
        }));

    public async Task InitializeAsync()
    {
        _admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        _employee = await CreateUserAsync("Employee");
        _engineer = await CreateUserAsync("Engineer");
        _manager = await CreateUserAsync("Manager");
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var adminId = (await db.Users.SingleAsync(user => user.Email == "admin@resolveit.local")).Id;
        var engineer = await db.Users.SingleAsync(user => user.Email == Email("Engineer"));
        var manager = await db.Users.SingleAsync(user => user.Email == Email("Manager"));
        var employee = await db.Users.SingleAsync(user => user.Email == Email("Employee"));
        var mine = new Team { Name = $"Mine {_run}", TeamLeadUserId = manager.Id };
        var other = new Team { Name = $"Other {_run}" };
        db.AddRange(mine, other);
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(member => member.UserId == engineer.Id));
        engineer.TeamId = mine.Id;

        foreach (var (name, level, status) in new[] {
            ("public", KnowledgeAccessLevel.AllEmployees, KnowledgeApprovalStatus.Approved),
            ("staff", KnowledgeAccessLevel.StaffOnly, KnowledgeApprovalStatus.Approved),
            ("draft", KnowledgeAccessLevel.AllEmployees, KnowledgeApprovalStatus.Draft),
            ("rejected", KnowledgeAccessLevel.AllEmployees, KnowledgeApprovalStatus.Rejected),
            ("archived", KnowledgeAccessLevel.AllEmployees, KnowledgeApprovalStatus.Archived) })
        {
            var chunkId = Guid.NewGuid();
            var document = new KnowledgeDocument { Title = name, FileName = $"{name}.pdf", StorageKey = Guid.NewGuid().ToString("N"), CategoryId = Category,
                UploadedByUserId = adminId, AccessLevel = level, ApprovalStatus = status, ProcessingStatus = DocumentProcessingStatus.Completed,
                IndexingStatus = VectorIndexingStatus.Indexed, IndexedApprovalStatus = status };
            document.Chunks.Add(new() { Id = chunkId, ChunkText = $"Text of {name} {_run}.", PageNumber = 4, VectorId = chunkId.ToString() });
            db.Add(document);
            _ai.Index[document.Id] = new(new(name, "pdf", Category, "Network", null, null, "Approved", "AllEmployees"), [new(chunkId, 0, "x", 4)]);
        }

        AddIncident("mine", mine.Id, IncidentStatus.Resolved, "Password: hunter2 was reset by bob@example.com");
        AddIncident("other", other.Id, IncidentStatus.Closed, "Secret work note of the other team");
        AddIncident("own", null, IncidentStatus.Closed, "Internal remark about the requester", employee.Id, other.Id);
        AddIncident("assigned", other.Id, IncidentStatus.Resolved, "Assigned to the engineer, owned by the other team", assignedTo: engineer.Id);
        AddIncident("open", mine.Id, IncidentStatus.InProgress, "Still open");
        db.Add(new ProblemRecord { Title = $"known {_run}", Description = "D", RootCause = "Old firmware", Status = ProblemStatus.KnownError, IsApproved = true });
        db.Add(new ProblemRecord { Title = $"shared {_run}", Description = "D", RootCause = "Old driver", Status = ProblemStatus.Closed, IsApproved = true,
            Sharing = ProblemSharing.AllStaff });
        db.Add(new ProblemRecord { Title = $"unapproved {_run}", Description = "D", RootCause = "Not reviewed", Status = ProblemStatus.Closed,
            Sharing = ProblemSharing.AllStaff });
        db.Add(new ProblemRecord { Title = $"suspected {_run}", Description = "D", RootCause = "Unproven theory", Status = ProblemStatus.Investigating });
        await db.SaveChangesAsync();
        await IndexTicketsAsync();
        // Put the records that must not be used into the index anyway.
        foreach (var incident in await db.Incidents.Where(item => item.Title.EndsWith(_run)).ToListAsync())
            _ai.Index.TryAdd(incident.Id, Vector("incident"));
        foreach (var problem in await db.ProblemRecords.Where(item => item.Title.EndsWith(_run)).ToListAsync())
            _ai.Index.TryAdd(problem.Id, Vector("problem"));

        void AddIncident(string name, Guid? teamId, IncidentStatus status, string note, string? createdBy = null, Guid? team = null, string? assignedTo = null)
        {
            var incident = new Incident { TicketNumber = $"INC-{name}-{_run}", Title = $"{name} {_run}", Description = "The tunnel drops",
                CategoryId = Category, Category = "Network", Status = status, TeamId = teamId ?? team, CreatedByUserId = createdBy ?? adminId, AssignedToUserId = assignedTo,
                RootCause = "Old gateway firmware", IsDemoData = name == "mine",
                ResolutionSummary = status == IncidentStatus.InProgress ? null : "Restarted the gateway. api_key=abc123" };
            incident.Comments.Add(new() { AuthorUserId = adminId, Body = note, IsInternal = true });
            incident.Comments.Add(new() { AuthorUserId = adminId, Body = "Public reply", IsInternal = false });
            db.Add(incident);
        }
        static IndexDocumentRequest Vector(string type) =>
            new(new("x", null, null, null, null, null, "Approved", "StaffOnly", type), [new(Guid.NewGuid(), 0, "x", null)]);
    }

    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    [Fact]
    public async Task Employee_gets_only_approved_documents_for_all_employees()
    {
        Assert.Equal(["public"], await EvidenceAsync(_employee));
        Assert.Null(_ai.LastSearch!.Incidents); // Not even their own ticket.
        Assert.Empty(_ai.LastSearch.ProblemLevels);
        Assert.Equal(["AllEmployees"], _ai.LastSearch.AccessLevels);
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(_employee, workNotes: true)).StatusCode);
    }

    [Fact]
    public async Task Role_and_team_sent_by_the_browser_are_ignored()
    {
        _ai.LastAnswer = null;
        var response = await _employee.PostAsJsonAsync(Url + "?role=Admin", new { question = "How do I fix it?", role = "Admin", isAdmin = true,
            accessLevels = new[] { "StaffOnly" }, incidents = new { all = true }, problems = true, teamId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["public"], Titles());
        Assert.Equal(["AllEmployees"], _ai.LastSearch!.AccessLevels);
        Assert.Null(_ai.LastSearch.Incidents);
    }

    [Fact]
    public async Task Engineer_gets_finished_tickets_of_their_own_team_only()
    {
        Assert.Equal(["mine", "public", "shared", "staff"], await EvidenceAsync(_engineer));
        Assert.Equal(["StaffOnly"], _ai.LastSearch!.ProblemLevels);
        Assert.False(_ai.LastSearch!.Incidents!.All);
        Assert.Single(_ai.LastSearch.Incidents.TeamIds);
        Assert.DoesNotContain("other", JsonSerializer.Serialize(_ai.LastAnswer));

        // Moving the engineer takes effect at once, although the index has not changed.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        (await db.Users.SingleAsync(user => user.Email == Email("Engineer"))).TeamId = null;
        await db.SaveChangesAsync();
        Assert.Equal(["public", "shared", "staff"], await EvidenceAsync(_engineer));
    }

    [Fact]
    public async Task Manager_and_admin_get_concluded_problems_within_their_scope()
    {
        Assert.Equal(["known", "mine", "public", "shared", "staff"], await EvidenceAsync(_manager));
        Assert.Equal(["assigned", "known", "mine", "other", "own", "public", "shared", "staff"], await EvidenceAsync(_admin));
    }

    [Fact]
    public async Task Work_notes_are_used_only_on_request_and_without_secrets()
    {
        await EvidenceAsync(_engineer);
        var sent = JsonSerializer.Serialize(_ai.LastAnswer);
        Assert.DoesNotContain("was reset", sent);
        Assert.DoesNotContain("abc123", sent); // The resolution text is redacted too.

        Assert.Equal(["Work notes of", "mine", "public", "shared", "staff"], await EvidenceAsync(_engineer, workNotes: true));
        var note = _ai.LastAnswer!.Evidence.Single(item => item.Title.StartsWith("Work notes")).Text;
        Assert.Contains("was reset", note);
        Assert.DoesNotContain("hunter2", note);
        Assert.DoesNotContain("bob@example.com", note);
        Assert.DoesNotContain("Secret work note", JsonSerializer.Serialize(_ai.LastAnswer));
        // Work notes are never stored in the vector database.
        Assert.DoesNotContain("was reset", JsonSerializer.Serialize(_ai.Index.Values));
    }

    [Fact]
    public async Task Answer_contains_numbered_sources_quotes_and_an_explained_confidence()
    {
        _ai.Answer = request => new("answered",
            [new("Restart the gateway.", [new(Id(request, "public"), "Text of public")]),
             new("It worked before.", [new(Id(request, "mine"), "Restarted the gateway"), new(Id(request, "public"), "Text of public")])],
            new Dictionary<string, string> { [Id(request, "public")] = "direct", [Id(request, "mine")] = "partial" }, [], 0);
        var body = await BodyAsync(await AskAsync(_engineer));
        Assert.True(body.GetProperty("answered").GetBoolean());
        Assert.Equal("Restart the gateway. [1]\nIt worked before. [2][1]", body.GetProperty("answer").GetString());
        var source = body.GetProperty("sources")[0];
        Assert.Equal(("Document", "public", "public.pdf", 4, "Direct"), (source.GetProperty("type").GetString(), source.GetProperty("title").GetString(),
            source.GetProperty("reference").GetString(), source.GetProperty("pageNumber").GetInt32(), source.GetProperty("relevance").GetString()));
        Assert.Equal("Text of public", source.GetProperty("quotes")[0].GetString());
        Assert.Equal("Incident", body.GetProperty("sources")[1].GetProperty("type").GetString());
        Assert.Equal("Medium", body.GetProperty("confidence").GetProperty("level").GetString());
        Assert.Contains("not a probability", body.GetProperty("confidence").GetProperty("explanation").GetString());
    }

    [Fact]
    public async Task Missing_evidence_and_invalid_citations_give_no_answer()
    {
        _ai.Answer = _ => new("insufficient_evidence", [], new Dictionary<string, string>(), ["The gateway address"], 0);
        await AssertNoAnswerAsync("No source answered");
        _ai.Answer = _ => new("unverified", [], new Dictionary<string, string>(), [], 2);
        await AssertNoAnswerAsync("citations did not support it");
        // A source that was never sent, even if the AI service were to accept it.
        _ai.Answer = _ => new("answered", [new("Invented.", [new("S99", "quote")])], new Dictionary<string, string> { ["S99"] = "direct" }, [], 0);
        await AssertNoAnswerAsync("No source answered");

        async Task AssertNoAnswerAsync(string reason)
        {
            var body = await BodyAsync(await AskAsync(_employee));
            Assert.False(body.GetProperty("answered").GetBoolean());
            Assert.Empty(body.GetProperty("sources").EnumerateArray());
            Assert.DoesNotContain("Invented", body.ToString());
            Assert.Equal("None", body.GetProperty("confidence").GetProperty("level").GetString());
            Assert.Contains(reason, body.GetProperty("confidence").GetProperty("explanation").GetString());
        }
    }

    [Fact]
    public async Task Endpoint_requires_sign_in_validates_input_and_limits_use()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _employee.PostAsJsonAsync(Url, new { question = "" })).StatusCode);
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI account has no remaining credit.");
        var unavailable = await AskAsync(_employee);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.DoesNotContain("credit", await unavailable.Content.ReadAsStringAsync());
        for (var i = 0; i < 20; i++) await AskAsync(_employee);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AskAsync(_employee)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await AskAsync(_manager)).StatusCode); // The limit is per user.
    }

    [Fact]
    public async Task Tickets_follow_changes_and_leave_the_index_when_reopened()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = await db.Incidents.SingleAsync(item => item.Title == $"mine {_run}");
        Assert.Equal(incident.TeamId, _ai.Index[incident.Id].Metadata.TeamId);
        (incident.TeamId, incident.UpdatedAtUtc) = (null, DateTime.UtcNow);
        await db.SaveChangesAsync();
        await IndexTicketsAsync();
        Assert.Null(_ai.Index[incident.Id].Metadata.TeamId);
        (incident.Status, incident.ResolutionSummary, incident.UpdatedAtUtc) = (IncidentStatus.Reopened, null, DateTime.UtcNow);
        await db.SaveChangesAsync();
        await IndexTicketsAsync();
        Assert.DoesNotContain(incident.Id, _ai.Index.Keys);
    }

    [Fact]
    public async Task Every_use_of_work_notes_is_audited_and_unclear_notes_are_left_out()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = await db.Incidents.SingleAsync(item => item.Title == $"mine {_run}");
        db.Add(new IncidentComment { IncidentId = incident.Id, AuthorUserId = incident.CreatedByUserId, Body = "login for the switch: Blue$Horse77", IsInternal = true });
        await db.SaveChangesAsync();
        _ai.Answer = request => new("answered", [new("Restart it.", [new(Id(request, "public"), "Text of public")])],
            new Dictionary<string, string> { [Id(request, "public")] = "direct" }, [], 0);
        var body = await BodyAsync(await AskAsync(_engineer, workNotes: true));
        Assert.DoesNotContain("Horse77", JsonSerializer.Serialize(_ai.LastAnswer));
        Assert.Contains("1 work note(s) were left out", body.GetProperty("limitations").ToString());
        var entry = await db.AuditLogs.AsNoTracking().SingleAsync(item => item.Action == "Work notes used in AI answer" && item.EntityId == incident.Id.ToString());
        Assert.Contains("email 1, password 1; withheld: 1", entry.Details);
        Assert.DoesNotContain("hunter2", entry.Details);
    }

    [Fact]
    public async Task Work_notes_stay_out_when_the_feature_is_not_allowed()
    {
        // Emptying the setting is not possible through configuration, so another feature is named instead.
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("Redaction:WorkNoteFeatures:0", "Other"));
        using var client = factory.CreateClient();
        (await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(client, workNotes: true)).StatusCode);
    }

    [Fact]
    public async Task Similar_incidents_come_only_from_the_engineers_own_teams()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var ids = await db.Incidents.Where(item => item.Title.EndsWith(_run)).ToDictionaryAsync(item => item.Title.Split(' ', StringSplitOptions.None)[0], item => item.Id);
        var response = await _engineer.GetAsync($"/api/incidents/{ids["open"]}/similar");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var item = Assert.Single(JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal((ids["mine"], $"INC-mine-{_run}", "Old gateway firmware", 0.5, true), (item.GetProperty("id").GetGuid(), item.GetProperty("ticketNumber").GetString(),
            item.GetProperty("rootCause").GetString(), item.GetProperty("relevanceScore").GetDouble(), item.GetProperty("isDemoData").GetBoolean()));
        Assert.DoesNotContain("abc123", text);
        foreach (var hidden in new[] { "other", "own", "assigned" })
        {
            Assert.DoesNotContain(ids[hidden].ToString(), text);
            Assert.DoesNotContain($"{hidden} {_run}", text);
        }
        // The team limit is also part of the search itself, and no documents or problems are requested.
        Assert.Single(_ai.LastSearch!.Incidents!.TeamIds);
        Assert.False(_ai.LastSearch.Incidents.All || _ai.LastSearch.Incidents.Unassigned);
        Assert.Empty(_ai.LastSearch.AccessLevels);
        Assert.Empty(_ai.LastSearch.ProblemLevels);
        Assert.DoesNotContain("Still open", _ai.LastSearch.Query); // The work note.

        Assert.Equal(HttpStatusCode.Forbidden, (await _engineer.GetAsync($"/api/incidents/{ids["other"]}/similar")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _employee.GetAsync($"/api/incidents/{ids["own"]}/similar")).StatusCode);
        // An incident is never similar to itself, and weak matches are left out.
        Assert.Empty((await BodyAsync(await _engineer.GetAsync($"/api/incidents/{ids["mine"]}/similar"))).GetProperty("items").EnumerateArray());
        _ai.Similarity = id => id == ids["other"] ? 0.9 : id == ids["mine"] ? 0.7 : 0.1;
        var ranked = await BodyAsync(await _admin.GetAsync($"/api/incidents/{ids["open"]}/similar"));
        Assert.Equal([ids["other"], ids["mine"]], ranked.GetProperty("items").EnumerateArray().Select(entry => entry.GetProperty("id").GetGuid()));
        Assert.True(await db.AuditLogs.AnyAsync(entry => entry.Action == "Similar incidents searched" && entry.EntityId == ids["open"].ToString()));
    }

    [Fact]
    public async Task Problem_needs_approval_and_loses_it_when_the_content_changes()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var problem = await db.ProblemRecords.AsNoTracking().SingleAsync(item => item.Title == $"unapproved {_run}");
        var suspected = await db.ProblemRecords.AsNoTracking().SingleAsync(item => item.Title == $"suspected {_run}");
        var sharing = new { approved = true, sharing = (int)ProblemSharing.AllStaff };
        Assert.Equal(HttpStatusCode.Forbidden, (await _engineer.PutAsJsonAsync($"/api/problems/{problem.Id}/sharing", sharing)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _manager.PutAsJsonAsync($"/api/problems/{suspected.Id}/sharing", sharing)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _manager.PutAsJsonAsync($"/api/problems/{problem.Id}/sharing", sharing)).StatusCode);
        await IndexTicketsAsync();
        Assert.Equal("StaffOnly", _ai.Index[problem.Id].Metadata.AccessLevel);
        Assert.Contains("unapproved", await EvidenceAsync(_engineer));

        // Restricting it takes effect at once.
        await _manager.PutAsJsonAsync($"/api/problems/{problem.Id}/sharing", new { approved = true, sharing = (int)ProblemSharing.ManagersOnly });
        Assert.DoesNotContain("unapproved", await EvidenceAsync(_engineer));
        Assert.Contains("unapproved", await EvidenceAsync(_manager));
        await IndexTicketsAsync();
        Assert.Equal("ManagersOnly", _ai.Index[problem.Id].Metadata.AccessLevel);

        var changed = new { title = problem.Title, description = "New text", rootCause = problem.RootCause, status = (int)ProblemStatus.Closed };
        Assert.Equal(HttpStatusCode.OK, (await _manager.PutAsJsonAsync($"/api/problems/{problem.Id}", changed)).StatusCode);
        Assert.DoesNotContain("unapproved", await EvidenceAsync(_manager));
        await IndexTicketsAsync();
        Assert.DoesNotContain(problem.Id, _ai.Index.Keys);
    }

    [Fact]
    public async Task Indexed_text_has_all_fields_failures_can_be_retried_and_changes_are_audited()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = await db.Incidents.SingleAsync(item => item.Title == $"mine {_run}");
        (incident.Application, incident.ErrorMessage, incident.TroubleshootingSteps, incident.ResolvedAtUtc, incident.UpdatedAtUtc) =
            ("VPN", "IKE failed", "Checked the tunnel", new DateTime(2026, 3, 4), DateTime.UtcNow);
        await db.SaveChangesAsync();
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DocumentRejected);
        await IndexTicketsAsync();
        var status = await BodyAsync(await _admin.GetAsync("/api/ai/index"));
        Assert.Contains(status.GetProperty("failed").EnumerateArray(), item => item.GetProperty("sourceId").GetGuid() == incident.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await _manager.GetAsync("/api/ai/index")).StatusCode);

        _ai.IndexFailure = null;
        Assert.Equal(HttpStatusCode.OK, (await _admin.PostAsync("/api/ai/index/retry", null)).StatusCode);
        await IndexTicketsAsync();
        var text = string.Concat(_ai.Index[incident.Id].Chunks.Select(chunk => chunk.Text));
        foreach (var expected in new[] { $"Incident: INC-mine-{_run}", $"Title: mine {_run}", "Category: Network", "Priority: P", "Application: VPN",
            "Error message: IKE failed", "Root cause: Old gateway firmware", "Resolution: Restarted the gateway.", "Resolved on: 2026-03-04",
            "Troubleshooting steps: Checked the tunnel", "Description: The tunnel drops" })
            Assert.Contains(expected, text);
        Assert.DoesNotContain("abc123", text);
        var record = await db.AIIndexedRecords.AsNoTracking().SingleAsync(item => item.SourceId == incident.Id);
        Assert.Contains("access key 1", record.Redaction);
        var actions = await db.AuditLogs.Where(item => item.EntityId == incident.Id.ToString()).Select(item => item.Action).ToListAsync();
        Assert.Contains("AI indexing failed", actions);
        Assert.Contains("AI index entry written", actions);
    }

    [Fact]
    public async Task Demo_incidents_are_marked_repeatable_and_removable()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var seeder = new DemoDataSeeder(db);
        var added = await seeder.SeedAsync();
        Assert.InRange(added, 50, 100);
        Assert.Equal(0, await seeder.SeedAsync());
        var demo = await db.Incidents.Where(item => item.TicketNumber.StartsWith("DEMO-")).ToListAsync();
        Assert.Equal(added, demo.Select(item => item.Title).Distinct().Count());
        Assert.All(demo, item => Assert.True(item.IsDemoData && item.TeamId != null && item.ResolvedAtUtc > item.CreatedAtUtc && item.ResolvedAtUtc < DateTime.UtcNow));
        Assert.All(demo, item => Assert.DoesNotContain('{', item.Title + item.Description + item.ErrorMessage + item.TroubleshootingSteps + item.RootCause + item.ResolutionSummary));
        Assert.Equal(added, await seeder.RemoveAsync());
        Assert.True(await db.Incidents.AnyAsync(item => item.Title == $"mine {_run}"));
    }

    [Fact]
    public async Task Investigation_uses_only_authorized_and_redacted_text_and_changes_nothing()
    {
        var ids = await IncidentIdsAsync();
        var before = await SnapshotAsync(ids["open"]);
        _ai.Investigate = Report;
        var response = await _engineer.PostAsync($"/api/incidents/{ids["open"]}/investigations", null);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);

        var sent = _ai.LastInvestigation!;
        Assert.Equal(["mine", "public", "shared", "staff"], Mine(sent));
        Assert.Contains("Description: The tunnel drops", sent.Incident.Text);
        Assert.Equal("- Still open", sent.WorkNotes!.Text);
        var all = JsonSerializer.Serialize(sent);
        foreach (var secret in new[] { "hunter2", "abc123", "Secret work note", "was reset", $"other {_run}", $"assigned {_run}", $"known {_run}", $"unapproved {_run}" })
            Assert.DoesNotContain(secret, all);

        var body = JsonDocument.Parse(text).RootElement;
        var report = body.GetProperty("report");
        var similar = Assert.Single(report.GetProperty("similarIncidents").EnumerateArray());
        Assert.Equal((ids["mine"], "Old gateway firmware", "Both lose the tunnel."), (similar.GetProperty("id").GetGuid(),
            similar.GetProperty("rootCause").GetString(), similar.GetProperty("explanation").GetProperty("text").GetString()));
        Assert.Equal(1, report.GetProperty("potentialCauses").GetArrayLength()); // The one that cites an unknown source is dropped.
        Assert.True(report.GetProperty("steps")[0].GetProperty("changesSystem").GetBoolean());
        Assert.Equal(["CurrentIncident", "Incident", "Document"], report.GetProperty("sources").EnumerateArray().Select(item => item.GetProperty("type").GetString()));
        Assert.Equal(4, report.GetProperty("sources")[2].GetProperty("pageNumber").GetInt32());
        var assessment = report.GetProperty("assessment");
        Assert.Equal(("Strong", "Medium"), (assessment.GetProperty("evidenceStrength").GetString(), assessment.GetProperty("confidence").GetProperty("level").GetString()));
        Assert.Contains("demo data", assessment.GetProperty("limitations").ToString());

        // Status, priority, history and comments of the incident are the same as before.
        Assert.Equal(before, await SnapshotAsync(ids["open"]));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var stored = await db.AIInvestigations.Include(item => item.Sources).SingleAsync(item => item.IncidentId == ids["open"]);
        Assert.Equal(sent.Evidence.Count, stored.Sources.Count); // Uncited sources are stored too.
        Assert.Equal(2, stored.Sources.Count(item => item.Number != null));
        var actions = await db.AuditLogs.Where(item => item.EntityId == ids["open"].ToString()).Select(item => item.Action).ToListAsync();
        Assert.Contains("AI investigation created", actions);
        Assert.Contains("Work notes used in AI investigation", actions);
    }

    [Fact]
    public async Task Investigation_is_only_for_staff_who_may_open_the_incident()
    {
        var ids = await IncidentIdsAsync();
        using var anonymous = _factory.CreateClient();
        foreach (var (client, incident, expected) in new[] {
            (anonymous, "open", HttpStatusCode.Unauthorized), (_employee, "own", HttpStatusCode.Forbidden),
            (_engineer, "other", HttpStatusCode.Forbidden), (_manager, "other", HttpStatusCode.Forbidden) })
        {
            var url = $"/api/incidents/{ids[incident]}/investigations";
            Assert.Equal(expected, (await client.PostAsync(url, null)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync(url + "/latest")).StatusCode);
            Assert.Equal(expected, (await client.PutAsJsonAsync($"{url}/{Guid.NewGuid()}/feedback", new { feedbackType = "Helpful" })).StatusCode);
        }
        Assert.Null(_ai.LastInvestigation);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PostAsync($"/api/incidents/{Guid.NewGuid()}/investigations", null)).StatusCode);
    }

    [Fact]
    public async Task Stored_report_is_hidden_from_colleagues_who_may_not_read_all_its_sources()
    {
        var ids = await IncidentIdsAsync();
        var url = $"/api/incidents/{ids["open"]}/investigations";
        _ai.Investigate = Report;
        // The admin's report was written with other teams' incidents and a problem for managers only.
        var adminReport = await BodyAsync(await _admin.PostAsync(url, null));
        Assert.Contains("other", Mine(_ai.LastInvestigation!));
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync(url + "/latest")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.GetAsync(url + "/latest")).StatusCode);
        var feedback = new { feedbackType = "Helpful", comments = "x" };
        Assert.Equal(HttpStatusCode.NotFound, (await _engineer.PutAsJsonAsync($"{url}/{adminReport.GetProperty("id").GetGuid()}/feedback", feedback)).StatusCode);

        // The engineer's own report can be read by both, until one of its sources may no longer be used.
        await _engineer.PostAsync(url, null);
        var own = await BodyAsync(await _engineer.GetAsync(url + "/latest"));
        Assert.Equal("Engineer", own.GetProperty("requestedBy").GetString());
        Assert.False(own.GetProperty("isOutdated").GetBoolean());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        (await db.Incidents.SingleAsync(item => item.Id == ids["open"])).UpdatedAtUtc = DateTime.UtcNow.AddSeconds(1);
        await db.SaveChangesAsync();
        Assert.True((await BodyAsync(await _engineer.GetAsync(url + "/latest"))).GetProperty("isOutdated").GetBoolean());
        (await db.Incidents.SingleAsync(item => item.Id == ids["mine"])).Status = IncidentStatus.Reopened;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.GetAsync(url + "/latest")).StatusCode);
    }

    [Fact]
    public async Task Investigation_can_be_repeated_and_rated_and_explains_failures()
    {
        var ids = await IncidentIdsAsync();
        var url = $"/api/incidents/{ids["open"]}/investigations";
        // Nothing useful was found: a report without causes, steps or confidence.
        var empty = await BodyAsync(await _engineer.PostAsync(url, null));
        Assert.Equal("None", empty.GetProperty("report").GetProperty("assessment").GetProperty("confidence").GetProperty("level").GetString());
        Assert.Empty(empty.GetProperty("report").GetProperty("similarIncidents").EnumerateArray());
        _ai.Investigate = Report;
        var second = (await BodyAsync(await _engineer.PostAsync(url, null))).GetProperty("id").GetGuid();
        Assert.Equal(second, (await BodyAsync(await _engineer.GetAsync(url + "/latest"))).GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.BadRequest, (await _engineer.PutAsJsonAsync($"{url}/{second}/feedback", new { comments = "x" })).StatusCode);
        foreach (var helpful in new[] { true, false })
            Assert.Equal(HttpStatusCode.NoContent, (await _engineer.PutAsJsonAsync($"{url}/{second}/feedback", new { feedbackType = helpful ? "Helpful" : "MissingInformation", comments = " Step 2 was wrong " })).StatusCode);
        var mine = (await BodyAsync(await _engineer.GetAsync(url + "/latest"))).GetProperty("myFeedback");
        Assert.Equal(("MissingInformation", "Step 2 was wrong"), (mine.GetProperty("feedbackType").GetString(), mine.GetProperty("comments").GetString()));

        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI account has no remaining credit.");
        var failed = await _engineer.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain("credit", await failed.Content.ReadAsStringAsync());
        Assert.Equal(second, (await BodyAsync(await _engineer.GetAsync(url + "/latest"))).GetProperty("id").GetGuid()); // The old report stays.
        for (var i = 0; i < 2; i++) await _engineer.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await _engineer.PostAsync(url, null)).StatusCode);
    }

    private const string Chats = "/api/ai/conversations";

    [Fact]
    public async Task Conversation_is_stored_with_citations_and_belongs_to_one_user()
    {
        _ai.Answer = Cite("mine", "public");
        var response = await ChatAsync(_engineer, null, "How do I fix the tunnel? password: hunter2");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var chat = await BodyAsync(response);
        var id = chat.GetProperty("id").GetGuid();
        Assert.DoesNotContain("hunter2", chat.ToString());
        Assert.StartsWith("How do I fix the tunnel?", chat.GetProperty("title").GetString());
        var messages = chat.GetProperty("messages");
        Assert.Equal(["User", "Assistant"], messages.EnumerateArray().Select(item => item.GetProperty("role").GetString()));
        Assert.Equal("Restart it. [1][2]", messages[1].GetProperty("text").GetString());
        Assert.Equal(["Incident", "Document"], messages[1].GetProperty("answer").GetProperty("sources").EnumerateArray().Select(item => item.GetProperty("type").GetString()));

        var list = await BodyAsync(await _engineer.GetAsync(Chats));
        Assert.True(list.GetProperty("canUseWorkNotes").GetBoolean());
        Assert.Equal(id, list.GetProperty("items")[0].GetProperty("id").GetGuid());

        // For everyone else, administrators included, the conversation does not exist.
        var answerId = messages[1].GetProperty("id").GetGuid();
        foreach (var client in new[] { _employee, _manager, _admin })
        {
            Assert.DoesNotContain(id.ToString(), await client.GetStringAsync(Chats));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Chats}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ChatAsync(client, id, "And then?")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"{Chats}/{id}/messages/{answerId}/feedback", new { feedbackType = "Helpful" })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Chats}/{id}")).StatusCode);
        }
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Chats)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ChatAsync(anonymous, null, "Hello there")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.PutAsJsonAsync($"{Chats}/{id}/messages/{answerId}/feedback", new { feedbackType = "Unhelpful", comments = " Too short " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _engineer.PutAsJsonAsync($"{Chats}/{id}/messages/{messages[0].GetProperty("id").GetGuid()}/feedback", new { feedbackType = "Helpful" })).StatusCode);
        var feedback = (await BodyAsync(await _engineer.GetAsync($"{Chats}/{id}"))).GetProperty("messages")[1].GetProperty("feedback");
        Assert.Equal(("Unhelpful", "Too short"), (feedback.GetProperty("feedbackType").GetString(), feedback.GetProperty("comments").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.DeleteAsync($"{Chats}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _engineer.GetAsync($"{Chats}/{id}")).StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        Assert.False(await db.Set<AiConversationMessage>().AnyAsync(item => item.ConversationId == id));
        Assert.True(await db.AuditLogs.AnyAsync(item => item.EntityId == id.ToString() && item.Action == "AI conversation deleted"));
    }

    [Fact]
    public async Task Employee_conversation_uses_approved_documents_only()
    {
        _ai.Answer = Cite("public");
        var chat = await BodyAsync(await ChatAsync(_employee, null, "What about incidents, problems and work notes?"));
        var id = chat.GetProperty("id").GetGuid();
        Assert.Equal(["public"], Titles());
        await ChatAsync(_employee, id, "And staff documents?");
        Assert.Equal(["public"], Titles());
        Assert.False((await BodyAsync(await _employee.GetAsync(Chats))).GetProperty("canUseWorkNotes").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await ChatAsync(_employee, id, "Show notes", workNotes: true)).StatusCode);
        var open = (await IncidentIdsAsync())["open"];
        Assert.Equal(HttpStatusCode.Forbidden, (await _employee.GetAsync($"/api/incidents/{open}/investigations/latest")).StatusCode);
    }

    [Fact]
    public async Task Follow_up_uses_earlier_questions_but_never_earlier_answers()
    {
        _ai.Answer = Cite("mine");
        var id = (await BodyAsync(await ChatAsync(_engineer, null, "Why does the tunnel drop?"))).GetProperty("id").GetGuid();
        Assert.Empty(_ai.LastQuestion!.PreviousQuestions);
        _ai.Understand = _ => new("How do I restart the tunnel?", "How do I restart the tunnel? gateway reboot");
        var chat = await BodyAsync(await ChatAsync(_engineer, id, "How do I restart it?"));
        Assert.Equal(["Why does the tunnel drop?"], _ai.LastQuestion.PreviousQuestions);
        Assert.Equal("How do I restart the tunnel? gateway reboot", _ai.LastSearch!.Query);
        Assert.Equal("How do I restart the tunnel?", _ai.LastAnswer!.Question);
        Assert.DoesNotContain("Restart it.", JsonSerializer.Serialize(_ai.LastQuestion) + JsonSerializer.Serialize(_ai.LastAnswer));
        Assert.Equal(4, chat.GetProperty("messages").GetArrayLength());
        Assert.Equal("How do I restart it?", chat.GetProperty("messages")[2].GetProperty("text").GetString());
        Assert.Equal("How do I restart the tunnel?", chat.GetProperty("messages")[3].GetProperty("answer").GetProperty("searchedFor").GetString());
    }

    [Fact]
    public async Task Answers_are_hidden_when_a_source_may_no_longer_be_read()
    {
        // The past incident was given to the model but not cited. It still counts.
        _ai.Answer = request => Cite("public")(request) with { UsedSources = [Id(request, "public"), Id(request, "mine")] };
        var id = (await BodyAsync(await ChatAsync(_engineer, null, "Secret first question?"))).GetProperty("id").GetGuid();
        _ai.Answer = request => Cite("public")(request) with { UsedSources = [Id(request, "public")] };
        var before = await BodyAsync(await ChatAsync(_engineer, id, "Harmless second question?"));
        Assert.DoesNotContain(before.GetProperty("messages").EnumerateArray(), item => item.GetProperty("isHidden").GetBoolean());

        await MoveEngineerAsync(null);
        var text = await _engineer.GetStringAsync($"{Chats}/{id}");
        Assert.DoesNotContain("Secret first", text);
        var messages = JsonDocument.Parse(text).RootElement.GetProperty("messages");
        Assert.Equal([true, true, false, false], messages.EnumerateArray().Select(item => item.GetProperty("isHidden").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, messages[1].GetProperty("answer").ValueKind);
        Assert.DoesNotContain("Secret first", await _engineer.GetStringAsync(Chats)); // The title too.
        Assert.Equal(HttpStatusCode.NotFound, (await _engineer.PutAsJsonAsync($"{Chats}/{id}/messages/{messages[1].GetProperty("id").GetGuid()}/feedback", new { feedbackType = "Helpful" })).StatusCode);
        Assert.DoesNotContain("Secret first", await (await ChatAsync(_engineer, id, "Third question?")).Content.ReadAsStringAsync());
        Assert.Equal(["Harmless second question?"], _ai.LastQuestion!.PreviousQuestions);

        // An archived document hides the rest.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        foreach (var document in await db.KnowledgeDocuments.Where(item => item.Title == "public").ToListAsync()) document.ApprovalStatus = KnowledgeApprovalStatus.Archived;
        await db.SaveChangesAsync();
        Assert.DoesNotContain("question?", await _engineer.GetStringAsync($"{Chats}/{id}"));
    }

    [Fact]
    public async Task Staff_conversation_is_closed_after_a_change_to_employee()
    {
        // Even an answer without any source, which nothing else would hide.
        var id = (await BodyAsync(await ChatAsync(_engineer, null, "Question asked as staff?"))).GetProperty("id").GetGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
            var engineer = (await users.FindByEmailAsync(Email("Engineer")))!;
            var password = await users.GeneratePasswordResetTokenAsync(engineer);
            Assert.True((await users.ResetPasswordAsync(engineer, password, "Phase7_Test_123!")).Succeeded);
            await users.RemoveFromRolesAsync(engineer, await users.GetRolesAsync(engineer));
            Assert.True((await users.AddToRoleAsync(engineer, "Requester")).Succeeded);
        }
        var demoted = await SignInAsync(Email("Engineer"), "Phase7_Test_123!");
        Assert.Empty((await BodyAsync(await demoted.GetAsync(Chats))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await demoted.GetAsync($"{Chats}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ChatAsync(demoted, id, "Continue?")).StatusCode);
    }

    [Fact]
    public async Task Work_note_answers_are_redacted_and_follow_the_incident()
    {
        _ai.Answer = Cite("Work notes");
        var chat = await BodyAsync(await ChatAsync(_engineer, null, "What did the team note?", workNotes: true));
        Assert.Equal("WorkNote", chat.GetProperty("messages")[1].GetProperty("answer").GetProperty("sources")[0].GetProperty("type").GetString());
        Assert.DoesNotContain("hunter2", JsonSerializer.Serialize(_ai.LastAnswer));
        await MoveEngineerAsync(null);
        chat = await BodyAsync(await _engineer.GetAsync($"{Chats}/{chat.GetProperty("id").GetGuid()}"));
        Assert.True(chat.GetProperty("messages")[1].GetProperty("isHidden").GetBoolean());
    }

    [Fact]
    public async Task Failed_questions_are_not_stored_and_use_is_limited()
    {
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI account has no remaining credit.");
        var failed = await ChatAsync(_employee, null, "Is anyone there?");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain("credit", await failed.Content.ReadAsStringAsync());
        Assert.Empty((await BodyAsync(await _employee.GetAsync(Chats))).GetProperty("items").EnumerateArray());
        _ai.IndexFailure = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await ChatAsync(_employee, null, "?")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ChatAsync(_employee, Guid.NewGuid(), "Hello there")).StatusCode);
        HttpStatusCode last = default;
        for (var i = 0; i < 20 && last != HttpStatusCode.TooManyRequests; i++) last = (await ChatAsync(_employee, null, "Hello there")).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    private static Task<HttpResponseMessage> ChatAsync(HttpClient client, Guid? id, string question, bool workNotes = false) =>
        client.PostAsJsonAsync(id is null ? Chats : $"{Chats}/{id}/messages", new { question, includeWorkNotes = workNotes });

    private static Func<AnswerRequest, AnswerResult> Cite(params string[] titles) => request =>
    {
        var ids = titles.Select(title => Id(request, title)).ToList();
        return new("answered", [new("Restart it.", ids.Select(id => new AnswerCitation(id, "quote")).ToList())],
            ids.ToDictionary(id => id, _ => "direct"), [], 0, ids);
    };

    private async Task MoveEngineerAsync(Guid? teamId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        (await db.Users.SingleAsync(user => user.Email == Email("Engineer"))).TeamId = teamId;
        await db.SaveChangesAsync();
    }

    private static InvestigationResult Report(InvestigateRequest request)
    {
        string past = request.Evidence.First(item => item.Title.StartsWith("mine")).Id, guide = request.Evidence.First(item => item.Title == "public").Id;
        return new("test-llm", new("The tunnel drops.", [new("INC", "The tunnel drops")]), [],
            [new(past, "Both lose the tunnel.", [new(past, "The tunnel drops"), new("INC", "The tunnel drops")])],
            [new("Old firmware may be the cause.", [new(past, "Old gateway firmware")], ["Firmware version"]), new("Invented.", [new("S99", "x")], [])],
            [new("Restart the gateway.", "It helped before.", true, [new(guide, "Text of public")])], null, [], [], ["Firmware version"],
            new Dictionary<string, string> { [past] = "direct", [guide] = "direct" }, 0);
    }

    private string[] Mine(InvestigateRequest request) => request.Evidence.Where(item => item.Text.Contains(_run) || item.Title.EndsWith(_run))
        .Select(item => item.Title.Split(' ')[0]).Order(StringComparer.Ordinal).ToArray();

    private async Task<Dictionary<string, Guid>> IncidentIdsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        return (await db.Incidents.Where(item => item.Title.EndsWith(_run)).ToListAsync()).ToDictionary(item => item.Title.Split(' ')[0], item => item.Id);
    }

    private async Task<string> SnapshotAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var incident = await db.Incidents.AsNoTracking().SingleAsync(item => item.Id == id);
        return JsonSerializer.Serialize(incident) + JsonSerializer.Serialize((await db.IncidentHistory.AsNoTracking().SingleOrDefaultAsync(item => item.IncidentId == id))?.Steps) +
            await db.IncidentComments.CountAsync(item => item.IncidentId == id) + await db.IncidentAssignments.CountAsync(item => item.IncidentId == id);
    }

    private string Email(string role) => $"ai-{role.ToLowerInvariant()}-{_run}@resolveit.local";

    private static string Id(AnswerRequest request, string title) => request.Evidence.First(item => item.Title.StartsWith(title)).Id;

    private string[] Titles() => _ai.LastAnswer!.Evidence.Where(item => item.Title is "public" or "staff" or "draft" or "rejected" or "archived" ||
            item.Title.EndsWith(_run)).Where(item => !IsOldDocument(item)).Select(item => item.Title.StartsWith("Work notes") ? "Work notes of" : item.Title.Split(' ')[0]).Order(StringComparer.Ordinal).ToArray();

    // The in-memory database is shared by the tests of this class.
    private bool IsOldDocument(AnswerEvidence item) => !item.Text.Contains(_run) && !item.Title.EndsWith(_run);

    private async Task<string[]> EvidenceAsync(HttpClient client, bool workNotes = false)
    {
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, workNotes)).StatusCode);
        return Titles();
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, bool workNotes = false) =>
        client.PostAsJsonAsync(Url, new { question = "How do I fix the tunnel?", includeWorkNotes = workNotes });

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private async Task IndexTicketsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var indexer = scope.ServiceProvider.GetRequiredService<RecordIndexer>();
        while (await indexer.IndexNextAsync(default) == ProcessingOutcome.Processed) { }
    }

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<HttpClient> CreateUserAsync(string role)
    {
        var response = await _admin.PostAsJsonAsync("/api/users", new { displayName = role, email = Email(role), role = role == "Engineer" ? "Support Engineer" : role, department = "Operations",
            onboardingMethod = "temporaryPassword", activateImmediately = true,
            teamId = role == "Engineer" ? "11111111-1111-1111-1111-111111111111" : null });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await SignInAsync(Email(role), (await BodyAsync(response)).GetProperty("temporaryPassword").GetString()!);
    }
}
