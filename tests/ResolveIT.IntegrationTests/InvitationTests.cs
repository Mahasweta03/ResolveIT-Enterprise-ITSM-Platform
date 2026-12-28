using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResolveIT.Api.Services;

namespace ResolveIT.IntegrationTests;

public sealed class InvitationTests : IDisposable
{
    private const string Password = "Invited_Person_123!";
    private readonly TestApplicationFactory _factory = new();
    private readonly FakeSender _mail = new();
    private readonly string _email = $"invited-{Guid.NewGuid():N}@resolveit.local";
    private readonly HttpClient _admin, _guest;

    public InvitationTests()
    {
        var app = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAccountEmailSender>();
            services.AddSingleton<IAccountEmailSender>(_mail);
        }));
        (_admin, _guest) = (app.CreateClient(), app.CreateClient());
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private Task<HttpResponseMessage> InviteAsync() => _admin.PostAsJsonAsync("/api/users", new { displayName = "Invited Person", email = _email, role = "Requester" });

    private async Task<string> InvitedIdAsync()
    {
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_admin, "admin@resolveit.local", "ResolveIT_Test_Admin_123!")).StatusCode);
        var response = await InviteAsync();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var account = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(account.GetProperty("invitationSent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("setupUrl").ValueKind); // Only the invited person gets the link.
        return account.GetProperty("id").GetString()!;
    }

    private async Task<HttpStatusCode> SetupAsync(string body, string password = Password)
    {
        var link = body.Split('\n').Single(line => line.StartsWith("http"));
        Assert.Contains("/account/setup-password?", link);
        var query = HttpUtility.ParseQueryString(new Uri(link).Query);
        return (await _guest.PostAsJsonAsync("/api/auth/setup-password", new { userId = query["userId"], token = query["token"], password })).StatusCode;
    }

    [Fact]
    public async Task The_invited_person_sets_a_password_with_a_link_that_works_once()
    {
        var id = await InvitedIdAsync();
        var (recipient, body) = Assert.Single(_mail.Sent);
        Assert.Equal(_email, recipient);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_guest, _email, Password)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, await SetupAsync(body, "all-lower-case-letters")); // The link still works after a weak password.
        Assert.Equal(HttpStatusCode.OK, await SetupAsync(body));
        Assert.Equal(HttpStatusCode.BadRequest, await SetupAsync(body, "Somebody_Else_123!"));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_guest, _email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsync($"/api/users/{id}/invitation", null)).StatusCode);
    }

    [Fact]
    public async Task A_new_invitation_replaces_the_earlier_link()
    {
        var id = await InvitedIdAsync();
        Assert.Equal(HttpStatusCode.OK, (await _admin.PostAsync($"/api/users/{id}/invitation", null)).StatusCode);
        var sent = _mail.Sent.ToArray();
        Assert.Equal(2, sent.Length);
        Assert.Equal(HttpStatusCode.BadRequest, await SetupAsync(sent[0].Body));
        Assert.Equal(HttpStatusCode.OK, await SetupAsync(sent[1].Body));
    }

    [Fact]
    public async Task Deactivating_an_invited_person_cancels_the_link()
    {
        var id = await InvitedIdAsync();
        Assert.Equal(HttpStatusCode.OK, (await _admin.PatchAsJsonAsync($"/api/users/{id}/status", false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await SetupAsync(_mail.Sent.Single().Body));
    }

    [Fact]
    public async Task Only_administrators_can_invite()
    {
        var id = await InvitedIdAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await _guest.PostAsync($"/api/users/{id}/invitation", null)).StatusCode);
        foreach (var role in new[] { "Requester", "IncidentManager" })
        {
            var email = $"{role}-{Guid.NewGuid():N}@resolveit.local".ToLowerInvariant();
            Assert.Equal(HttpStatusCode.Created, (await _admin.PostAsJsonAsync("/api/users", new { displayName = role, email, role })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, await SetupAsync(_mail.Sent.Last().Body));
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_guest, email, Password)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _guest.PostAsync($"/api/users/{id}/invitation", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _guest.PostAsJsonAsync("/api/users", new { displayName = "Nobody", email = "nobody@resolveit.local", role = "Admin" })).StatusCode);
        }
    }

    public void Dispose() => _factory.Dispose();

    private sealed class FakeSender : IAccountEmailSender
    {
        public ConcurrentQueue<(string Recipient, string Body)> Sent { get; } = new();
        public bool IsConfigured => true;

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue((recipient, body));
            return Task.CompletedTask;
        }
    }
}
