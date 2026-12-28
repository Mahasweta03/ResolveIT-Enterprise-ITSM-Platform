using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api.Services;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Ai;
using Microsoft.Extensions.Configuration;

namespace ResolveIT.IntegrationTests;

public sealed class AiServiceTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    private const string Key = "test-key-that-is-at-least-32-characters";
    private const string StatusJson =
        """{"service":"ResolveIT AI Service","version":"0.1.0","environment":"testing","uptime_seconds":1.5,"qdrant":"available"}""";

    [Fact]
    public async Task Client_sends_key_and_request_id_and_reads_status()
    {
        HttpRequestMessage? sent = null;
        var client = CreateClient((request, _) => { sent = request; return Task.FromResult(Respond(HttpStatusCode.OK, StatusJson)); });

        var status = await client.GetStatusAsync();

        Assert.Equal(new AiSystemStatus("ResolveIT AI Service", "0.1.0", "testing", 1.5, "available"), status);
        Assert.Equal("http://ai.test/api/v1/system/status", sent!.RequestUri!.ToString());
        Assert.Equal(Key, Assert.Single(sent.Headers.GetValues("X-API-Key")));
        Assert.NotEmpty(Assert.Single(sent.Headers.GetValues("X-Request-ID")));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{}", AiServiceFailure.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError, "{}", AiServiceFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "not json", AiServiceFailure.InvalidResponse)]
    public async Task Client_maps_bad_responses(HttpStatusCode code, string body, AiServiceFailure expected)
    {
        var client = CreateClient((_, _) => Task.FromResult(Respond(code, body)));
        Assert.Equal(expected, (await Assert.ThrowsAsync<AiServiceException>(() => client.GetStatusAsync())).Failure);
    }

    [Fact]
    public async Task Client_sends_a_document_and_reads_chunks_or_the_rejection_reason()
    {
        HttpRequestMessage? sent = null;
        string? body = null;
        var client = CreateClient(async (request, cancellation) =>
        {
            sent = request;
            body = await request.Content!.ReadAsStringAsync(cancellation);
            return Respond(HttpStatusCode.OK, """{"page_count":3,"character_count":4,"metadata":{"title":"T","author":null},"chunks":[{"index":0,"text":"text","page_number":2,"metadata":{"section":"S","page_end":3,"character_count":4}}]}""");
        });
        var document = await client.ExtractDocumentAsync(new MemoryStream("file"u8.ToArray()), ResolveIT.Domain.Enums.KnowledgeFileType.Pdf);
        Assert.Equal("http://ai.test/api/v1/documents/extract?file_type=pdf", sent!.RequestUri!.ToString());
        Assert.Equal("file", body);
        Assert.Equal(3, document.PageCount);
        Assert.Equal(new ExtractedChunk(0, "text", 2, new("S", 3, 4)), Assert.Single(document.Chunks));

        client = CreateClient((_, _) => Task.FromResult(Respond(HttpStatusCode.UnprocessableEntity,
            """{"error":"document_error","message":"The file is damaged."}""")));
        var error = await Assert.ThrowsAsync<AiServiceException>(() =>
            client.ExtractDocumentAsync(new MemoryStream(), ResolveIT.Domain.Enums.KnowledgeFileType.Pdf));
        Assert.Equal(AiServiceFailure.DocumentRejected, error.Failure);
        Assert.Equal("The file is damaged.", error.UserMessage);
    }

    [Fact]
    public async Task Client_uses_the_index_contract_and_reads_the_outage_reason()
    {
        var (id, chunk, vector) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var requests = new List<(string Call, string Body)>();
        var responses = new Queue<HttpResponseMessage>([
            Respond(HttpStatusCode.OK, $$"""{"embedding_model":"m@2","vectors":[{"chunk_id":"{{chunk}}","vector_id":"{{vector}}"}],"embedded_count":1,"reused_count":0}"""),
            Respond(HttpStatusCode.OK, $$"""{"embedding_model":"m@2","documents":{"{{id}}":1},"outdated_document_ids":["{{chunk}}"]}"""),
            Respond(HttpStatusCode.OK, $$"""{"embedding_model":"m@2","hits":[{"source_type":"incident","vector_id":"{{vector}}","document_id":"{{id}}","chunk_id":"{{chunk}}","score":0.5}]}"""),
            new HttpResponseMessage(HttpStatusCode.NoContent),
            Respond(HttpStatusCode.ServiceUnavailable, """{"error":"dependency_error","message":"No quota."}""")]);
        var client = CreateClient(async (request, cancellation) =>
        {
            requests.Add(($"{request.Method} {request.RequestUri!.AbsolutePath}",
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellation)));
            return responses.Dequeue();
        });

        var indexed = await client.IndexDocumentAsync(id, new(new("T", "pdf", id, "Network", null, null, "Approved", "StaffOnly"), [new(chunk, 0, "text", 4)]));
        Assert.Equal(new IndexedVector(chunk, vector), Assert.Single(indexed.Vectors));
        Assert.Contains("\"approval_status\":\"Approved\"", requests[0].Body);
        Assert.Contains("\"page_number\":4", requests[0].Body);
        var summary = await client.GetIndexSummaryAsync();
        Assert.Equal((1, chunk), (summary.Documents[id], Assert.Single(summary.OutdatedDocumentIds)));
        Assert.Equal(new VectorSearchHit(vector, "incident", id, chunk, 0.5), Assert.Single(await client.SearchIndexAsync(new("q", 5, ["AllEmployees"], null, new(TeamIds: [id])))));
        Assert.Contains("\"access_levels\":[\"AllEmployees\"]", requests[2].Body);
        Assert.Equal(id, JsonDocument.Parse(requests[2].Body).RootElement.GetProperty("incidents").GetProperty("team_ids")[0].GetGuid());
        await client.DeleteIndexedDocumentAsync(id);
        Assert.Equal([$"PUT /api/v1/index/documents/{id}", "GET /api/v1/index/documents", "POST /api/v1/index/search",
            $"DELETE /api/v1/index/documents/{id}"], requests.Select(request => request.Call));

        var error = await Assert.ThrowsAsync<AiServiceException>(() => client.DeleteIndexedDocumentAsync(id));
        Assert.Equal((AiServiceFailure.DependencyUnavailable, "No quota."), (error.Failure, error.UserMessage));
    }

    [Fact]
    public async Task Client_records_speed_tokens_and_failures_but_not_abandoned_calls()
    {
        var recorder = new ListRecorder();
        var respond = (string usage) =>
        {
            var response = Respond(HttpStatusCode.OK, """{"question":"q","search_query":"q"}""");
            response.Headers.Add("X-AI-Usage", usage);
            return Task.FromResult(response);
        };
        var client = CreateClient((_, _) => respond("""{"embedding_ms":1,"embedding_tokens":2,"vector_search_ms":3,"language_model_ms":4,"language_model_calls":5,"input_tokens":6,"output_tokens":7}"""), recorder);
        await client.UnderstandAsync(new("secret question", []));
        var metric = Assert.Single(recorder.Items);
        Assert.Equal((AiOperations.Understand, null, 1, 2, 3), (metric.Operation, metric.Failure, metric.EmbeddingMs, metric.EmbeddingTokens, metric.VectorSearchMs));
        Assert.Equal((4, 5, 6, 7), (metric.LanguageModelMs, metric.LanguageModelCalls, metric.InputTokens, metric.OutputTokens));
        Assert.NotEmpty(metric.CorrelationId!);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(metric));

        await CreateClient((_, _) => respond("broken"), recorder).UnderstandAsync(new("q", []));
        Assert.Equal((null, null), (recorder.Items[1].Failure, recorder.Items[1].InputTokens));
        await Assert.ThrowsAsync<AiServiceException>(() => CreateClient(NeverRespond, recorder).SearchIndexAsync(new("q", 1, [], null)));
        Assert.Equal((AiOperations.Search, "TimedOut"), (recorder.Items[2].Operation, recorder.Items[2].Failure));
        Assert.InRange(recorder.Items[2].DurationMs, 900, 10_000);

        using var cancellation = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateClient(NeverRespond, recorder).SearchIndexAsync(new("q", 1, [], null), cancellation.Token));
        await Assert.ThrowsAsync<AiServiceException>(() => CreateClient((_, _) => throw new HttpRequestException("x"), recorder).GetStatusAsync());
        Assert.Equal(3, recorder.Items.Count); // Status checks are not measured either.
    }

    private sealed class ListRecorder : IAiMetricsRecorder
    {
        public List<ResolveIT.Domain.Entities.AiRequestMetric> Items { get; } = [];
        public Task RecordAsync(ResolveIT.Domain.Entities.AiRequestMetric metric) { Items.Add(metric); return Task.CompletedTask; }
    }

    [Fact]
    public async Task Client_maps_connection_failure()
    {
        var client = CreateClient((_, _) => throw new HttpRequestException("refused"));
        Assert.Equal(AiServiceFailure.Unreachable, (await Assert.ThrowsAsync<AiServiceException>(() => client.GetStatusAsync())).Failure);
    }

    [Fact]
    public async Task Client_times_out_using_the_configured_limit()
    {
        var client = CreateClient(NeverRespond);
        Assert.Equal(AiServiceFailure.TimedOut, (await Assert.ThrowsAsync<AiServiceException>(() => client.GetStatusAsync())).Failure);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_a_timeout()
    {
        using var cancellation = new CancellationTokenSource(50);
        var client = CreateClient(NeverRespond);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetStatusAsync(cancellation.Token));
    }

    [Theory]
    [InlineData(false, "", "", 0, true)]
    [InlineData(true, "http://ai.test", Key, 30, true)]
    [InlineData(true, "http://ai.test", "short", 30, false)]
    [InlineData(true, "not-a-url", Key, 30, false)]
    [InlineData(true, "http://ai.test", Key, 0, false)]
    public void Options_are_validated_only_when_enabled(bool enabled, string url, string key, int timeout, bool valid) =>
        Assert.Equal(valid, new AiServiceOptions { Enabled = enabled, BaseUrl = url, ApiKey = key, TimeoutSeconds = timeout }.IsValid());

    [Fact]
    public async Task Status_endpoint_requires_sign_in()
    {
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/ai/status")).StatusCode);
    }

    [Fact]
    public async Task Status_endpoint_reports_disabled_by_default()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" });
        login.EnsureSuccessStatusCode();

        var body = await client.GetFromJsonAsync<JsonElement>("/api/ai/status");

        Assert.False(body.GetProperty("available").GetBoolean());
        Assert.Equal("Disabled", body.GetProperty("failure").GetString());
    }

    private static IAiServiceClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond, IAiMetricsRecorder? metrics = null)
    {
        // Built through the real registration, so its base address, key and timeout are what gets tested.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiService:Enabled"] = "true",
            ["AiService:BaseUrl"] = "http://ai.test",
            ["AiService:ApiKey"] = Key,
            ["AiService:TimeoutSeconds"] = "1"
        }).Build();
        var services = new ServiceCollection().AddLogging().AddAiService(configuration);
        if (metrics is not null) services.AddSingleton(metrics);
        services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => new StubHandler(respond)));
        return services.BuildServiceProvider().GetRequiredService<IAiServiceClient>();
    }

    private static async Task<HttpResponseMessage> NeverRespond(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("Unreachable");
    }

    private static HttpResponseMessage Respond(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
