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

    private static IAiServiceClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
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
