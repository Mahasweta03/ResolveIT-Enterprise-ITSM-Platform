using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api.Services;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Ai;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.IntegrationTests;

/// <summary>The security review: forbidden access, secrets on their way to OpenAI, the audit history, feedback and monitoring.</summary>
public sealed partial class AiAnswerTests
{
    [Fact]
    public async Task Every_ai_endpoint_needs_a_sign_in_and_is_audited()
    {
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(item => item.RoutePattern.RawText is { } route && (route.StartsWith("api/ai") || route.Contains("/similar") ||
                route.Contains("/investigations") || route.StartsWith("api/knowledge/search") || route.EndsWith("/file"))).ToList();
        Assert.InRange(endpoints.Count, 18, 60);
        using var anonymous = _factory.CreateClient();
        foreach (var endpoint in endpoints)
        {
            Assert.NotNull(endpoint.Metadata.GetMetadata<AiFeatureAttribute>());
            Assert.NotNull(endpoint.Metadata.GetMetadata<IAuthorizeData>());
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            var url = "/" + System.Text.RegularExpressions.Regex.Replace(endpoint.RoutePattern.RawText!, @"\{[^}]+\}", Guid.NewGuid().ToString());
            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0];
            var response = await anonymous.SendAsync(new(new(method), url) { Content = method == "GET" ? null : JsonContent.Create(new { }) });
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {url}: {response.StatusCode}");
        }
        Assert.Empty(_ai.Sent.Where(item => !item.Contains("metadata", StringComparison.OrdinalIgnoreCase))); // Only the index of the test setup.
    }

    [Fact]
    public async Task Forbidden_requests_fail_and_are_recorded_as_denied()
    {
        var ids = await IncidentIdsAsync();
        Guid draft;
        using (var scope = _factory.Services.CreateScope())
            draft = (await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().KnowledgeDocuments.FirstAsync(item => item.Title == "draft")).Id;
        _ai.Answer = Cite("mine");
        var chat = (await BodyAsync(await ChatAsync(_engineer, null, "A private question?"))).GetProperty("id").GetGuid();
        var sent = _ai.Sent.Count;

        await ExpectAsync(_engineer, HttpMethod.Get, $"/api/incidents/{ids["other"]}", HttpStatusCode.Forbidden, null);
        await ExpectAsync(_engineer, HttpMethod.Get, $"/api/incidents/{ids["other"]}/similar", HttpStatusCode.Forbidden, "Denied");
        await ExpectAsync(_engineer, HttpMethod.Post, $"/api/incidents/{ids["other"]}/investigations", HttpStatusCode.Forbidden, "Denied");
        await ExpectAsync(_employee, HttpMethod.Get, $"/api/incidents/{ids["own"]}/investigations/latest", HttpStatusCode.Forbidden, "Denied"); // Even for their own ticket.
        await ExpectAsync(_employee, HttpMethod.Get, $"/api/incidents/{ids["mine"]}/similar", HttpStatusCode.Forbidden, "Denied");
        await ExpectAsync(_employee, HttpMethod.Get, "/api/ai/intelligence", HttpStatusCode.Forbidden, "Denied");
        await ExpectAsync(_employee, HttpMethod.Get, "/api/problems", HttpStatusCode.Forbidden, null);
        await ExpectAsync(_engineer, HttpMethod.Get, "/api/problems", HttpStatusCode.Forbidden, null);
        await ExpectAsync(_employee, HttpMethod.Get, $"/api/knowledge/documents/{draft}/file", HttpStatusCode.NotFound, "Not available");
        await ExpectAsync(_manager, HttpMethod.Get, $"/api/ai/conversations/{chat}", HttpStatusCode.NotFound, "Not available");
        await ExpectAsync(_admin, HttpMethod.Get, $"/api/ai/conversations/{chat}", HttpStatusCode.NotFound, "Not available");
        foreach (var client in new[] { _employee, _engineer, _manager })
            await ExpectAsync(client, HttpMethod.Get, "/api/ai/monitoring", HttpStatusCode.Forbidden, "Denied");
        Assert.Equal(sent, _ai.Sent.Count); // Nothing went to the AI service.

        async Task ExpectAsync(HttpClient client, HttpMethod method, string url, HttpStatusCode status, string? outcome)
        {
            var response = await client.SendAsync(new(method, url));
            Assert.True(status == response.StatusCode, $"{method} {url}: {response.StatusCode}");
            Assert.DoesNotContain(_run, await response.Content.ReadAsStringAsync()); // No title or ticket number in the refusal.
            if (outcome is null) return;
            var entry = await AuditAsync(response);
            Assert.Equal((outcome, client == _employee ? "Employee" : null), (entry.Outcome, client == _employee ? entry.Actor!.DisplayName : null));
            Assert.Contains($"HTTP {(int)status}", entry.Details);
        }
    }

    [Theory]
    [InlineData("Draft", false, false)]
    [InlineData("PendingApproval", false, false)]
    [InlineData("Rejected", false, false)]
    [InlineData("Archived", false, false)]
    [InlineData("Approved", true, true)]
    public async Task Document_status_decides_for_answers_search_and_download(string status, bool staff, bool everyone)
    {
        foreach (var (title, level, department) in new[] { ("all", KnowledgeAccessLevel.AllEmployees, false), ("staffonly", KnowledgeAccessLevel.StaffOnly, false),
            ("ourdepartment", KnowledgeAccessLevel.DepartmentOnly, true), ("otherdepartment", KnowledgeAccessLevel.DepartmentOnly, false) })
        {
            var id = await AddDocumentAsync($"{title} {_run}", level, Enum.Parse<KnowledgeApprovalStatus>(status), department);
            await CheckAsync(_employee, title is "all" or "ourdepartment" && everyone);
            await CheckAsync(_engineer, title is "all" or "staffonly" && staff);

            async Task CheckAsync(HttpClient client, bool expected)
            {
                Assert.Equal(HttpStatusCode.OK, (await AskAsync(client)).StatusCode);
                Assert.Equal(expected, _ai.LastAnswer!.Evidence.Any(item => item.Title == $"{title} {_run}"));
                var found = await (await client.PostAsJsonAsync("/api/knowledge/search", new { query = "tunnel" })).Content.ReadAsStringAsync();
                Assert.Equal(expected, found.Contains($"{title} {_run}"));
                // The test documents have no stored file, so a permitted download says that the file is missing.
                var file = await client.GetAsync($"/api/knowledge/documents/{id}/file");
                Assert.Equal(expected, (await file.Content.ReadAsStringAsync()).Contains("stored file is missing"));
            }
        }
    }

    [Fact]
    public async Task No_secret_of_a_work_note_reaches_the_ai_service_the_response_or_the_audit_history()
    {
        string[] secrets = ["Winter2026", "k3y-abc-999", "ghp_abcdefghijklmnopqrstuvwxyz0123", "dbS3cret", "jane.roe@example.com", "98765 43210", "4111 1111 1111 1111", "Blue$Horse77", "searchPw1"];
        var ids = await IncidentIdsAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            var author = (await db.Users.SingleAsync(user => user.Email == "admin@resolveit.local")).Id;
            foreach (var body in new[] { "Password is Winter2026! and api_key=k3y-abc-999", "Pushed with ghp_abcdefghijklmnopqrstuvwxyz0123 yesterday",
                "Server=db;User Id=app;Password=dbS3cret;Encrypt=True", "Jane: jane.roe@example.com, +91 98765 43210, card 4111 1111 1111 1111",
                "The login for the old server: try Blue$Horse77", "SAFEMARKER the tunnel was restarted" })
                foreach (var incident in new[] { ids["mine"], ids["open"] })
                    db.Add(new IncidentComment { IncidentId = incident, AuthorUserId = author, Body = body, IsInternal = true });
            await db.SaveChangesAsync();
        }
        _ai.Answer = Cite("mine");
        var responses = new List<HttpResponseMessage>
        {
            await AskAsync(_engineer, workNotes: true),
            await ChatAsync(_engineer, null, "Why? password: searchPw1", workNotes: true),
            await _engineer.PostAsync($"/api/incidents/{ids["open"]}/investigations", null),
            await _engineer.GetAsync($"/api/incidents/{ids["open"]}/similar"),
            await _engineer.PostAsJsonAsync("/api/ai/intelligence/summary", new { weeks = 13 }),
            await _engineer.PostAsJsonAsync("/api/knowledge/search", new { query = "tunnel password: searchPw1" })
        };
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var everything = string.Join('\n', _ai.Sent.Concat(await Task.WhenAll(responses.Select(response => response.Content.ReadAsStringAsync()))));
        Assert.Contains("SAFEMARKER", everything); // The notes were really used.
        var audit = new List<AuditLog>();
        foreach (var response in responses) audit.Add(await AuditAsync(response));
        using (var scope = _factory.Services.CreateScope())
            everything += string.Join('\n', await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().AuditLogs.Select(item => item.Details).ToListAsync());
        foreach (var secret in secrets) Assert.DoesNotContain(secret, everything.Replace("\\u002B", "+"));

        Assert.All(audit, entry => Assert.Equal("Allowed", entry.Outcome));
        foreach (var kind in new[] { "access key", "access token", "card number", "email", "password", "phone" }) Assert.Contains(kind, audit[0].Details);
        Assert.Contains("texts withheld: 1", audit[0].Details);
        Assert.Equal((await BodyAsync(responses[1])).GetProperty("id").GetString(), audit[1].EntityId); // The new conversation.
        Assert.Contains($"Incident {ids["mine"]}", audit[0].Details);
        Assert.Contains("redacted: password", audit[5].Details);

        // Without the option, no note is sent at all.
        _ai.Sent.Clear();
        _ai.Answer = Cite("public"); // The employee does not get the incident, so it cannot be cited.
        await AskAsync(_engineer);
        await AskAsync(_employee);
        Assert.DoesNotContain("SAFEMARKER", string.Join('\n', _ai.Sent));
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(_employee, workNotes: true)).StatusCode);
    }

    [Fact]
    public async Task Search_text_that_cannot_be_checked_is_not_sent()
    {
        var sent = _ai.Sent.Count;
        var found = await _employee.PostAsJsonAsync("/api/knowledge/search", new { query = "normal text" });
        Assert.Equal((HttpStatusCode.OK, sent + 1), (found.StatusCode, _ai.Sent.Count));
        // A pattern that is too slow for a text makes the check fail.
        using var strict = _factory.WithWebHostBuilder(builder => builder.UseSetting("Redaction:CustomPatterns:0:Name", "slow")
            .UseSetting("Redaction:CustomPatterns:0:Pattern", @"(a+)+\d"));
        using var client = strict.CreateClient(new() { HandleCookies = true });
        (await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" })).EnsureSuccessStatusCode();
        sent = _ai.Sent.Count;
        var text = new string('a', 60);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync("/api/knowledge/search", new { query = text })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(Chats, new { question = text })).StatusCode);
        Assert.Equal(sent, _ai.Sent.Count);
    }

    [Theory]
    [InlineData("Helpful")]
    [InlineData("Unhelpful")]
    [InlineData("IncorrectAnswer")]
    [InlineData("MissingInformation")]
    [InlineData("IncorrectCitation")]
    public async Task Feedback_is_stored_once_per_user_and_shown_to_administrators_without_secrets(string type)
    {
        _ai.Answer = Cite("mine");
        var chat = await BodyAsync(await ChatAsync(_engineer, null, "Is it the gateway?"));
        var answer = chat.GetProperty("messages")[1].GetProperty("id").GetGuid();
        var url = $"{Chats}/{chat.GetProperty("id").GetGuid()}/messages/{answer}/feedback";
        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.PutAsJsonAsync(url, new { feedbackType = "Unhelpful" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.PutAsJsonAsync(url, new { feedbackType = type, comments = $" {type} {_run} password: hunter2 " })).StatusCode);
        foreach (var bad in new object[] { new { }, new { feedbackType = "Great" }, new { feedbackType = 77 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await _engineer.PutAsJsonAsync(url, bad)).StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var stored = await db.AIFeedback.Include(item => item.User).SingleAsync(item => item.ResponseId == answer);
        Assert.Equal((type, Email("Engineer"), AiResponseType.Answer), (stored.FeedbackType.ToString(), stored.User.Email, stored.ResponseType));
        Assert.InRange(stored.CreatedAtUtc, DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow);
        Assert.Equal($"{type} {_run} password: [password removed]", stored.Comments);

        var monitoring = await _admin.GetStringAsync("/api/ai/monitoring?days=7");
        Assert.Contains($"{type} {_run}", monitoring);
        Assert.DoesNotContain(Email("Engineer"), monitoring);
        Assert.Equal(HttpStatusCode.NoContent, (await _engineer.DeleteAsync($"{Chats}/{chat.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.False(await db.AIFeedback.AnyAsync(item => item.ResponseId == answer));
    }

    [Fact]
    public async Task Monitoring_adds_up_stored_calls()
    {
        using var factory = new TestApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            var now = DateTime.UtcNow;
            for (var i = 1; i <= 20; i++)
                db.Add(new AiRequestMetric { Operation = AiOperations.Search, CreatedAtUtc = now, DurationMs = i * 10, EmbeddingMs = i, VectorSearchMs = 2, EmbeddingTokens = 3 });
            db.AddRange(
                new AiRequestMetric { Operation = AiOperations.Understand, CreatedAtUtc = now, LanguageModelMs = 100, InputTokens = 10, OutputTokens = 1 },
                new AiRequestMetric { Operation = AiOperations.Answer, CreatedAtUtc = now, LanguageModelMs = 900, InputTokens = 200, OutputTokens = 30 },
                new AiRequestMetric { Operation = AiOperations.Answer, CreatedAtUtc = now, DurationMs = 60000, LanguageModelMs = 60000, Failure = "TimedOut" },
                new AiRequestMetric { Operation = AiOperations.Index, CreatedAtUtc = now, Failure = "DependencyUnavailable" },
                new AiRequestMetric { Operation = AiOperations.Understand, CreatedAtUtc = now.AddDays(-10), InputTokens = 5000 });
            await db.SaveChangesAsync();
        }
        using var admin = factory.CreateClient(new() { HandleCookies = true });
        (await admin.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" })).EnsureSuccessStatusCode();
        var data = await BodyAsync(await admin.GetAsync("/api/ai/monitoring?days=7"));
        var totals = data.GetProperty("totals");
        int Total(string name) => totals.GetProperty(name).GetInt32();
        Assert.Equal((1, 20, 24, 2), (Total("questions"), Total("searches"), Total("calls"), Total("failedCalls")));
        Assert.Equal((60, 210, 31), (Total("embeddingTokens"), Total("inputTokens"), Total("outputTokens")));
        var latencies = data.GetProperty("latencies").EnumerateArray().ToDictionary(item => item.GetProperty("name").GetString()!,
            item => (item.GetProperty("count").GetInt32(), item.GetProperty("medianMs").GetInt32(), item.GetProperty("p95Ms").GetInt32(), item.GetProperty("maxMs").GetInt32()));
        Assert.Equal((20, 100, 190, 200), latencies["Whole search"]);
        Assert.Equal((20, 10, 19, 20), latencies["Embedding of a question"]);
        Assert.Equal((1, 900, 900, 900), latencies["Language model: write and check an answer"]); // Without the failed one.
        Assert.Equal(1, data.GetProperty("indexing").GetProperty("failedCalls").GetInt32());
        Assert.Equal((7, 1, 2), (data.GetProperty("daily").GetArrayLength(), data.GetProperty("daily")[6].GetProperty("questions").GetInt32(), data.GetProperty("daily")[6].GetProperty("failedCalls").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/ai/monitoring?days=0")).StatusCode);
    }

    private async Task<AuditLog> AuditAsync(HttpResponseMessage response)
    {
        var correlation = Assert.Single(response.Headers.GetValues(AiAuditMiddleware.CorrelationHeader));
        using var scope = _factory.Services.CreateScope();
        var entry = Assert.Single(await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().AuditLogs.Include(item => item.Actor)
            .Where(item => item.CorrelationId == correlation && item.Action.StartsWith("AI access")).ToListAsync());
        Assert.NotNull(entry.ActorUserId);
        Assert.InRange(entry.CreatedAtUtc, DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow);
        return entry;
    }

    private async Task<Guid> AddDocumentAsync(string title, KnowledgeAccessLevel level, KnowledgeApprovalStatus status, bool employeeDepartment)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
        var department = new Department { Name = $"{title} {Guid.NewGuid():N}"[..40] };
        db.Add(department);
        var employee = await db.Users.SingleAsync(user => user.Email == Email("Employee"));
        if (employeeDepartment) employee.DepartmentId = department.Id;
        var chunkId = Guid.NewGuid();
        var document = new KnowledgeDocument { Title = title, FileName = "x.pdf", StorageKey = Guid.NewGuid().ToString("N"), CategoryId = Category,
            UploadedByUserId = employee.Id, AccessLevel = level, ApprovalStatus = status, ProcessingStatus = DocumentProcessingStatus.Completed,
            DepartmentId = level == KnowledgeAccessLevel.DepartmentOnly ? department.Id : null, IndexingStatus = VectorIndexingStatus.Indexed, IndexedApprovalStatus = status };
        document.Chunks.Add(new() { Id = chunkId, ChunkText = $"Text of {title}.", VectorId = chunkId.ToString() });
        db.Add(document);
        await db.SaveChangesAsync();
        _ai.Index[document.Id] = new(new(title, "pdf", Category, "Network", null, null, "Approved", "AllEmployees"), [new(chunkId, 0, "x", null)]);
        return document.Id;
    }
}
