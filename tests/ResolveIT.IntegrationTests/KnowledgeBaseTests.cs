using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api.Services;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;

namespace ResolveIT.IntegrationTests;

public sealed class KnowledgeBaseTests : IClassFixture<TestApplicationFactory>, IDisposable
{
    private const string Category = "10000000-0000-0000-0000-000000000003";
    private const string Url = "/api/knowledge/documents";
    private readonly string _storage = Path.Combine(Path.GetTempPath(), $"resolveit-tests-{Guid.NewGuid():N}");
    private readonly FakeAi _ai = new();
    private readonly WebApplicationFactory<Program> _factory;

    public KnowledgeBaseTests(TestApplicationFactory factory) => _factory = factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("KnowledgeBase:StoragePath", _storage);
        builder.ConfigureTestServices(services =>
        {
            // Tests run the processor themselves, so the background worker must not compete with them.
            services.Remove(services.Single(service => service.ImplementationType == typeof(KnowledgeProcessingWorker)));
            services.AddSingleton<IAiServiceClient>(_ai);
        });
    });

    public void Dispose()
    {
        _factory.Dispose();
        if (Directory.Exists(_storage)) Directory.Delete(_storage, true);
    }

    [Fact]
    public async Task Document_is_uploaded_processed_reviewed_reprocessed_and_deleted()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        var document = await UploadAsync(admin, "Gateway guide", "..\\..\\etc/guide.txt");
        var id = document.GetProperty("id").GetGuid();
        Assert.Equal("guide.txt", document.GetProperty("fileName").GetString());
        Assert.Equal("Draft", document.GetProperty("approvalStatus").GetString());
        Assert.Equal("Queued", document.GetProperty("processingStatus").GetString());
        var storedFile = Assert.Single(Directory.GetFiles(_storage));
        Assert.Matches("^[0-9a-f]{32}$", Path.GetFileName(storedFile));

        Assert.Equal(HttpStatusCode.NoContent, await SetStatusAsync(admin, id, "PendingApproval"));
        Assert.Equal(HttpStatusCode.Conflict, await SetStatusAsync(admin, id, "Approved")); // Not processed yet.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"{Url}/{id}/reprocess", null)).StatusCode); // Already queued.

        await ProcessAsync();
        var details = await admin.GetFromJsonAsync<JsonElement>($"{Url}/{id}");
        Assert.Equal("Completed", details.GetProperty("document").GetProperty("processingStatus").GetString());
        Assert.Equal(2, details.GetProperty("chunkCount").GetInt32());
        Assert.Equal(0, details.GetProperty("embeddedChunkCount").GetInt32());
        var chunk = (await admin.GetFromJsonAsync<JsonElement>($"{Url}/{id}/chunks")).GetProperty("items")[1];
        Assert.Equal(2, chunk.GetProperty("pageNumber").GetInt32());
        Assert.Contains("\"section\":\"Setup\"", chunk.GetProperty("metadata").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, await SetStatusAsync(admin, id, "Rejected")); // A reason is required.
        Assert.Equal(HttpStatusCode.NoContent, await SetStatusAsync(admin, id, "Approved"));
        Assert.Equal(HttpStatusCode.Conflict, await SetStatusAsync(admin, id, "Draft"));

        // A failed reprocess reports the reason and keeps the earlier text.
        _ai.Failure = new AiServiceException(AiServiceFailure.DocumentRejected, userMessage: "The file is damaged.");
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync($"{Url}/{id}/reprocess", null)).StatusCode);
        await ProcessAsync();
        details = await admin.GetFromJsonAsync<JsonElement>($"{Url}/{id}");
        Assert.Equal("The file is damaged.", details.GetProperty("document").GetProperty("processingError").GetString());
        Assert.Equal(2, details.GetProperty("chunkCount").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Url}/{id}")).StatusCode);
        Assert.Empty(Directory.GetFiles(_storage));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Readers_see_only_approved_documents_their_access_level_allows()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        using var employee = await CreateUserAsync(admin, "Employee", "Knowledge Finance");
        using var manager = await CreateUserAsync(admin, "Manager", "Knowledge Operations");
        var departments = await admin.GetFromJsonAsync<JsonElement>("/api/departments");
        var finance = departments.EnumerateArray().Single(item => item.GetProperty("name").GetString() == "Knowledge Finance")
            .GetProperty("id").GetString();

        var prefix = $"Scope {Guid.NewGuid():N}";
        var ids = new Dictionary<string, Guid>();
        foreach (var (name, level, department) in new[]
            { ("everyone", "AllEmployees", null), ("staff", "StaffOnly", null), ("finance", "DepartmentOnly", finance), ("draft", "AllEmployees", null) })
            ids[name] = (await UploadAsync(admin, $"{prefix} {name}", "file.txt", level, department)).GetProperty("id").GetGuid();
        for (var i = 0; i < ids.Count; i++) await ProcessAsync();
        foreach (var name in new[] { "everyone", "staff", "finance" })
        {
            await SetStatusAsync(admin, ids[name], "PendingApproval");
            Assert.Equal(HttpStatusCode.NoContent, await SetStatusAsync(admin, ids[name], "Approved"));
        }

        Assert.Equal(["everyone", "finance"], await VisibleAsync(employee));
        Assert.Equal(["everyone", "staff"], await VisibleAsync(manager));
        Assert.Equal(["draft", "everyone", "finance", "staff"], await VisibleAsync(admin));
        Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync($"{Url}/{ids["finance"]}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"{Url}/{ids["staff"]}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"{Url}/{ids["draft"]}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{Url}/{ids["finance"]}/file")).StatusCode);

        // Editing the free-text department on the profile must not grant access.
        var profile = await manager.PutAsJsonAsync("/api/auth/profile", new { displayName = "Manager", department = "Knowledge Finance" });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{Url}/{ids["finance"]}/file")).StatusCode);

        await SetStatusAsync(admin, ids["everyone"], "Archived");
        Assert.Equal(["finance"], await VisibleAsync(employee));

        // Management endpoints are for admins only, and other users do not see internal fields.
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"{Url}/{ids["staff"]}/chunks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await SetStatusAsync(manager, ids["staff"], "Archived"));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"{Url}/{ids["staff"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostFileAsync(manager, "Not allowed", "file.txt", "text"u8.ToArray())).StatusCode);
        var item = (await manager.GetFromJsonAsync<JsonElement>($"{Url}?search={prefix}")).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("uploadedBy").ValueKind);

        async Task<string[]> VisibleAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>($"{Url}?search={prefix}")).GetProperty("items").EnumerateArray()
                .Select(document => document.GetProperty("title").GetString()![(prefix.Length + 1)..]).Order().ToArray();
    }

    [Fact]
    public async Task Document_is_indexed_and_follows_status_changes_reprocessing_and_deletion()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        var id = (await UploadAsync(admin, "Index me", "file.txt")).GetProperty("id").GetGuid();
        await ProcessAsync();
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI API key is not configured.");
        for (var i = 0; i < 5; i++) Assert.Equal(ProcessingOutcome.RetryLater, await IndexAsync()); // Outages never fail it.
        Assert.Equal(("Pending", "The OpenAI API key is not configured.", 0), await StateAsync());

        _ai.IndexFailure = null;
        Assert.Equal(ProcessingOutcome.Processed, await IndexAsync());
        Assert.Equal(("Indexed", null, 2), await StateAsync());
        Assert.Equal(ProcessingOutcome.NothingQueued, await IndexAsync());
        var sent = _ai.Index[id];
        Assert.Equal(("Draft", "StaffOnly", "Network", "txt"),
            (sent.Metadata.ApprovalStatus, sent.Metadata.AccessLevel, sent.Metadata.Category, sent.Metadata.FileType));
        Assert.Equal([("First.", 1), ("Second.", 2)], sent.Chunks.Select(chunk => (chunk.Text, chunk.PageNumber!.Value)));

        // A status change is sent. One made while the document is being indexed is not lost.
        await SetStatusAsync(admin, id, "PendingApproval");
        Assert.Equal("Pending", (await StateAsync()).Status);
        _ai.DuringIndex = async () => await SetStatusAsync(admin, id, "Approved");
        await IndexAsync();
        Assert.Equal("PendingApproval", _ai.Index[id].Metadata.ApprovalStatus);
        _ai.DuringIndex = null;
        await IndexAsync();
        Assert.Equal("Approved", _ai.Index[id].Metadata.ApprovalStatus);
        Assert.Equal("Indexed", (await StateAsync()).Status);

        // Repeated bad responses fail it. Reprocessing recovers.
        await admin.PostAsync($"{Url}/{id}/reprocess", null);
        await ProcessAsync();
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.TimedOut);
        for (var i = 0; i < KnowledgeIndexer.MaxFailedAttempts; i++) await IndexAsync();
        Assert.Equal("Failed", (await StateAsync()).Status);
        Assert.Equal(ProcessingOutcome.NothingQueued, await IndexAsync());
        _ai.IndexFailure = null;
        await admin.PostAsync($"{Url}/{id}/reprocess", null);
        await ProcessAsync();
        await IndexAsync();
        Assert.Equal(("Indexed", null, 2), await StateAsync());

        // Vectors lost, or made by another model, are created again.
        _ai.Index.Clear();
        Assert.True(await ReconcileAsync());
        Assert.Equal("Pending", (await StateAsync()).Status);
        await IndexAsync();
        _ai.Model = "new-model@2";
        await ReconcileAsync();
        await IndexAsync();
        Assert.Equal("new-model@2", (await DetailsAsync()).GetProperty("embeddingModel").GetString());

        // Deleting works while the vector database is down. The leftover vectors are removed later.
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.Unreachable);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Url}/{id}")).StatusCode);
        Assert.False(await ReconcileAsync());
        Assert.Contains(id, _ai.Index.Keys);
        _ai.IndexFailure = null;
        Assert.True(await ReconcileAsync());
        Assert.DoesNotContain(id, _ai.Index.Keys);

        // Deleted while it is being indexed.
        var second = (await UploadAsync(admin, "Delete me", "file.txt")).GetProperty("id").GetGuid();
        await ProcessAsync();
        _ai.DuringIndex = async () => await admin.DeleteAsync($"{Url}/{second}");
        await IndexAsync();
        Assert.DoesNotContain(second, _ai.Index.Keys);

        Task<JsonElement> DetailsAsync() => admin.GetFromJsonAsync<JsonElement>($"{Url}/{id}");
        async Task<(string Status, string? Error, int Embedded)> StateAsync()
        {
            var details = await DetailsAsync();
            var document = details.GetProperty("document");
            return (document.GetProperty("indexingStatus").GetString()!, document.GetProperty("indexingError").GetString(),
                details.GetProperty("embeddedChunkCount").GetInt32());
        }
    }

    [Fact]
    public async Task Search_returns_only_what_sql_allows_even_when_the_index_returns_everything()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        using var employee = await CreateUserAsync(admin, "Employee", "Search Finance");
        using var manager = await CreateUserAsync(admin, "Manager", "Search Operations");
        var departments = await admin.GetFromJsonAsync<JsonElement>("/api/departments");
        var finance = departments.EnumerateArray().Single(item => item.GetProperty("name").GetString() == "Search Finance").GetProperty("id").GetString();
        var ids = new Dictionary<string, Guid>();
        foreach (var (name, level, department) in new[]
            { ("everyone", "AllEmployees", null), ("staff", "StaffOnly", null), ("finance", "DepartmentOnly", finance), ("draft", "AllEmployees", null) })
        {
            ids[name] = (await UploadAsync(admin, name, "file.txt", level, department)).GetProperty("id").GetGuid();
            await ProcessAsync();
            if (name == "draft") continue;
            await SetStatusAsync(admin, ids[name], "PendingApproval");
            await SetStatusAsync(admin, ids[name], "Approved");
        }
        while (await IndexAsync() != ProcessingOutcome.NothingQueued) { }

        // The fake index ignores the filter and returns every vector, like an index with outdated permissions.
        Assert.Equal(["everyone", "finance"], await SearchAsync(employee));
        Assert.Equal(["AllEmployees"], _ai.LastSearch!.AccessLevels);
        Assert.Equal(Guid.Parse(finance!), _ai.LastSearch.DepartmentId);
        Assert.Equal(["everyone", "staff"], await SearchAsync(manager));
        Assert.Equal(["AllEmployees", "StaffOnly"], _ai.LastSearch.AccessLevels);
        Assert.Equal(["everyone", "finance", "staff"], await SearchAsync(admin));

        await SetStatusAsync(admin, ids["everyone"], "Archived"); // Hidden at once, before the index is updated.
        Assert.Equal(["finance"], await SearchAsync(employee));

        Assert.Equal(HttpStatusCode.BadRequest, (await employee.PostAsJsonAsync("/api/knowledge/search", new { query = "" })).StatusCode);
        _ai.IndexFailure = new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: "The OpenAI API key is not configured.");
        var unavailable = await employee.PostAsJsonAsync("/api/knowledge/search", new { query = "gateway" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.DoesNotContain("OpenAI", await unavailable.Content.ReadAsStringAsync());
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/knowledge/search", new { query = "gateway" })).StatusCode);

        async Task<string[]> SearchAsync(HttpClient client)
        {
            var response = await client.PostAsJsonAsync("/api/knowledge/search", new { query = "gateway", limit = 20 });
            response.EnsureSuccessStatusCode();
            var results = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
            Assert.All(results, result => Assert.Contains(result.GetProperty("text").GetString(), new[] { "First.", "Second." }));
            return results.Select(result => result.GetProperty("documentId").GetGuid())
                .Where(ids.ContainsValue).Distinct().Select(id => ids.Single(pair => pair.Value == id).Key).Order().ToArray();
        }
    }

    [Fact]
    public async Task An_outage_keeps_the_job_queued_but_repeated_timeouts_fail_it()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        var id = (await UploadAsync(admin, "Outage", "file.txt")).GetProperty("id").GetGuid();
        _ai.Failure = new AiServiceException(AiServiceFailure.Unreachable);
        for (var i = 0; i < 5; i++) Assert.Equal(ProcessingOutcome.RetryLater, await ProcessAsync());
        Assert.Equal(DocumentProcessingStatus.Queued, await StatusAsync());

        _ai.Failure = new AiServiceException(AiServiceFailure.TimedOut);
        for (var i = 0; i < KnowledgeDocumentProcessor.MaxFailedAttempts; i++) await ProcessAsync();
        Assert.Equal(DocumentProcessingStatus.Failed, await StatusAsync());

        async Task<DocumentProcessingStatus> StatusAsync()
        {
            using var scope = _factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().KnowledgeDocuments
                .SingleAsync(document => document.Id == id)).ProcessingStatus;
        }
    }

    [Fact]
    public async Task Uploads_whose_content_does_not_match_are_rejected_and_not_stored()
    {
        using var admin = await SignInAsync("admin@resolveit.local", "ResolveIT_Test_Admin_123!");
        var program = "MZ\0\0program"u8.ToArray();
        foreach (var (name, content) in new[]
            { ("a.pdf", program), ("a.docx", program), ("a.txt", program), ("a.exe", program), ("a.txt", Array.Empty<byte>()) })
            Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync(admin, "Bad upload", name, content)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostFileAsync(admin, "No department", "a.txt", "text"u8.ToArray(), "DepartmentOnly")).StatusCode);
        Assert.False(Directory.Exists(_storage));
    }

    [Fact]
    public void Validator_accepts_real_files_and_rejects_macros_and_oversized_files()
    {
        Assert.True(DocumentFileValidator.TryValidate("a.docx", Zip("[Content_Types].xml", "word/document.xml"), out var type, out _));
        Assert.Equal(KnowledgeFileType.Docx, type);
        Assert.True(DocumentFileValidator.TryValidate("a.PDF", "%PDF-1.7"u8.ToArray(), out _, out _));
        Assert.True(DocumentFileValidator.TryValidate("a.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("hi")], out _, out _));
        Assert.False(DocumentFileValidator.TryValidate("a.docx", Zip("other.xml"), out _, out _));
        Assert.False(DocumentFileValidator.TryValidate("a.docx",
            Zip("[Content_Types].xml", "word/document.xml", "word/vbaProject.bin"), out _, out var error));
        Assert.Contains("macros", error);
        Assert.False(DocumentFileValidator.TryValidate("a.txt", new byte[DocumentFileValidator.MaxBytes + 1], out _, out _));

        static byte[] Zip(params string[] names)
        {
            var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                foreach (var name in names) archive.CreateEntry(name);
            return stream.ToArray();
        }
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("..\\secret")]
    [InlineData("C:\\Windows\\win.ini")]
    public void Storage_rejects_keys_it_did_not_generate(string key) =>
        Assert.Throws<ArgumentException>(() => new LocalDocumentStorage(_storage).OpenRead(key));

    private async Task<ProcessingOutcome> ProcessAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KnowledgeDocumentProcessor>().ProcessNextAsync(default);
    }

    private async Task<ProcessingOutcome> IndexAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KnowledgeIndexer>().IndexNextAsync(default);
    }

    private async Task<bool> ReconcileAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KnowledgeIndexer>().ReconcileAsync(default);
    }

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<HttpClient> CreateUserAsync(HttpClient admin, string role, string department)
    {
        var email = $"kb-{Guid.NewGuid():N}@resolveit.local";
        var response = await admin.PostAsJsonAsync("/api/users",
            new { displayName = role, email, role, department, onboardingMethod = "temporaryPassword", activateImmediately = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<JsonElement>();
        return await SignInAsync(email, user.GetProperty("temporaryPassword").GetString()!);
    }

    private static async Task<JsonElement> UploadAsync(HttpClient client, string title, string fileName,
        string accessLevel = "StaffOnly", string? departmentId = null)
    {
        var response = await PostFileAsync(client, title, fileName, "Restart the gateway."u8.ToArray(), accessLevel, departmentId);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> PostFileAsync(HttpClient client, string title, string fileName, byte[] content,
        string accessLevel = "StaffOnly", string? departmentId = null)
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(content), "file", fileName },
            { new StringContent(title), "title" },
            { new StringContent(Category), "categoryId" },
            { new StringContent(accessLevel), "accessLevel" }
        };
        if (departmentId is not null) form.Add(new StringContent(departmentId), "departmentId");
        return client.PostAsync(Url, form);
    }

    private static async Task<HttpStatusCode> SetStatusAsync(HttpClient client, Guid id, string status) =>
        (await client.PatchAsJsonAsync($"{Url}/{id}/status",
            new { status = (int)Enum.Parse<KnowledgeApprovalStatus>(status) })).StatusCode;

    internal sealed class FakeAi : IAiServiceClient
    {
        public AiServiceException? Failure { get; set; }

        /// <summary>Everything that would have left the company network, as JSON.</summary>
        public List<string> Sent { get; } = [];
        private void Record(object request) => Sent.Add(JsonSerializer.Serialize(request));

        public Task<AiSystemStatus> GetStatusAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ExtractedDocument> ExtractDocumentAsync(Stream content, KnowledgeFileType fileType, CancellationToken cancellationToken = default) =>
            Failure is not null ? throw Failure : Task.FromResult(new ExtractedDocument(2, 20, new("Guide", null),
            [
                new(0, "First.", 1, new(null, 1, 6)),
                new(1, "Second.", 2, new("Setup", 2, 7))
            ]));

        // An index in memory. It makes no embeddings: search quality is covered by the live test of the AI service.
        public Dictionary<Guid, IndexDocumentRequest> Index { get; } = [];
        public string Model { get; set; } = "test-model@2";
        public AiServiceException? IndexFailure { get; set; }
        public Func<Task>? DuringIndex { get; set; }
        public VectorSearchRequest? LastSearch { get; private set; }
        public Func<Guid, double> Similarity { get; set; } = _ => 0.5;

        public async Task<IndexedDocument> IndexDocumentAsync(Guid documentId, IndexDocumentRequest request, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Record(request);
            if (DuringIndex is not null) await DuringIndex();
            Index[documentId] = request;
            return new(Model, request.Chunks.Select(chunk => new IndexedVector(chunk.Id, chunk.Id)).ToList());
        }

        public Task DeleteIndexedDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Index.Remove(documentId);
            return Task.CompletedTask;
        }

        public Task<IndexSummary> GetIndexSummaryAsync(CancellationToken cancellationToken = default) => IndexFailure is not null
            ? throw IndexFailure
            : Task.FromResult(new IndexSummary(Model, Index.ToDictionary(item => item.Key, item => item.Value.Chunks.Count), []));

        public UnderstandRequest? LastQuestion { get; set; }
        public Func<UnderstandRequest, UnderstoodQuestion> Understand { get; set; } = request => new(request.Question, request.Question);

        public Task<UnderstoodQuestion> UnderstandAsync(UnderstandRequest request, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Record(request);
            LastQuestion = request;
            return Task.FromResult(Understand(request));
        }

        public AnswerRequest? LastAnswer { get; set; }
        public Func<AnswerRequest, AnswerResult> Answer { get; set; } = _ => new("no_evidence", [], new Dictionary<string, string>(), [], 0);

        public SummarizeRequest? LastSummary { get; set; }
        public Func<SummarizeRequest, MetricsSummary> Summarize { get; set; } = _ => new("test-llm", [], [], [], [], [], 0);

        public Task<MetricsSummary> SummarizeAsync(SummarizeRequest request, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Record(request);
            LastSummary = request;
            return Task.FromResult(Summarize(request));
        }

        public InvestigateRequest? LastInvestigation { get; set; }
        public Func<InvestigateRequest, InvestigationResult> Investigate { get; set; } = _ =>
            new("test-llm", null, [], [], [], [], null, [], [], [], new Dictionary<string, string>(), 0);

        public Task<InvestigationResult> InvestigateAsync(InvestigateRequest request, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Record(request);
            LastInvestigation = request;
            return Task.FromResult(Investigate(request));
        }

        public Task<AnswerResult> AnswerAsync(AnswerRequest request, CancellationToken cancellationToken = default)
        {
            Record(request);
            LastAnswer = request;
            return Task.FromResult(Answer(request));
        }

        public Task<IReadOnlyList<VectorSearchHit>> SearchIndexAsync(VectorSearchRequest request, CancellationToken cancellationToken = default)
        {
            if (IndexFailure is not null) throw IndexFailure;
            Record(request);
            LastSearch = request;
            return Task.FromResult<IReadOnlyList<VectorSearchHit>>(Index.SelectMany(item => item.Value.Chunks
                .Select(chunk => new VectorSearchHit(chunk.Id, item.Value.Metadata.SourceType, item.Key, chunk.Id, 0.5, Similarity(item.Key)))).ToList());
        }
    }
}
