using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResolveIT.Api.Services;

namespace ResolveIT.IntegrationTests;

public sealed class PasswordResetTests : IDisposable
{
    private const string Email = "admin@resolveit.local";
    private const string Old = "ResolveIT_Test_Admin_123!";
    private const string New = "Another_Test_Admin_456!";
    private readonly TestApplicationFactory _factory = new();
    private readonly FakeSender _mail = new();

    private HttpClient Client() => _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IAccountEmailSender>();
        services.AddSingleton<IAccountEmailSender>(_mail);
    })).CreateClient(new WebApplicationFactoryClientOptions());

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string password) =>
        (await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password })).StatusCode;

    private static async Task<(HttpStatusCode Status, string Body)> ForgotAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<string> SentAsync(int count)
    {
        for (var wait = 0; wait < 100 && _mail.Bodies.Count < count; wait++) await Task.Delay(50);
        Assert.Equal(count, _mail.Bodies.Count);
        return _mail.Bodies.Last();
    }

    private static object ResetRequest(string body, string password)
    {
        var link = body.Split('\n').Single(line => line.StartsWith("http"));
        Assert.Contains("/account/reset-password?", link);
        var query = HttpUtility.ParseQueryString(new Uri(link).Query);
        return new { userId = query["userId"], token = query["token"], password };
    }

    [Fact]
    public async Task A_locked_out_user_gets_a_link_that_works_once()
    {
        var client = Client();
        for (var attempt = 0; attempt < 5; attempt++) await LoginAsync(client, "Wrong_Password_1!");
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(client, Old));

        Assert.Equal(HttpStatusCode.OK, (await ForgotAsync(client, Email)).Status);
        var body = await SentAsync(1);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/reset-password", ResetRequest(body, "short"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/reset-password", ResetRequest(body, New))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, New));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(client, Old));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/reset-password", ResetRequest(body, Old))).StatusCode);
    }

    [Fact]
    public async Task The_answer_does_not_show_who_has_an_account()
    {
        var client = Client();
        var known = await ForgotAsync(client, Email);
        await SentAsync(1);
        Assert.Equal(known, await ForgotAsync(client, "nobody@resolveit.local"));
        Assert.Equal(known, await ForgotAsync(client, Email)); // Within a minute: no second email.
        await Task.Delay(200);
        Assert.Single(_mail.Bodies);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(known.Body).RootElement.GetProperty("developmentResetUrl").ValueKind);
    }

    [Fact]
    public async Task A_broken_mail_server_is_not_visible_and_the_user_can_try_again()
    {
        _mail.Fails = true;
        var client = Client();
        Assert.Equal(await ForgotAsync(client, "nobody@resolveit.local"), await ForgotAsync(client, Email));
        for (var wait = 0; wait < 100 && _mail.Attempts == 0; wait++) await Task.Delay(50);
        await Task.Delay(200);
        _mail.Fails = false;
        await ForgotAsync(client, Email);
        await SentAsync(1);
    }

    [Fact]
    public async Task Without_email_every_address_gets_the_same_honest_answer()
    {
        _mail.IsConfigured = false;
        var client = Client();
        var known = await ForgotAsync(client, Email);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, known.Status);
        Assert.Equal(known, await ForgotAsync(client, "nobody@resolveit.local"));
    }

    public void Dispose() => _factory.Dispose();

    private sealed class FakeSender : IAccountEmailSender
    {
        public ConcurrentQueue<string> Bodies { get; } = new();
        public volatile bool Fails;
        public volatile int Attempts;
        public bool IsConfigured { get; set; } = true;

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            Attempts++;
            if (Fails) throw new InvalidOperationException("The mail server is down.");
            Bodies.Enqueue(body);
            return Task.CompletedTask;
        }
    }
}
