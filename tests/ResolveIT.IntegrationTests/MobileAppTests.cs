using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ResolveIT.IntegrationTests;

public sealed class MobileAppTests : IDisposable
{
    private readonly TestApplicationFactory _factory = new();

    private static HttpRequestMessage Login(bool fromApp)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" })
        };
        if (fromApp) request.Headers.Add("X-ResolveIT-Client", "app");
        return request;
    }

    [Fact]
    public async Task The_app_signs_in_with_a_token_that_stops_working_after_signing_out()
    {
        var client = _factory.CreateClient();
        var login = await client.SendAsync(Login(fromApp: true));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Browsers_get_a_cookie_and_never_the_token()
    {
        var login = await _factory.CreateClient().SendAsync(Login(fromApp: false));
        Assert.Contains("httponly", string.Join(";", login.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(JsonValueKind.Null, (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").ValueKind);
    }

    [Theory]
    [InlineData("http://localhost", true)]
    [InlineData("capacitor://localhost", true)]
    [InlineData("https://example.com", false)]
    public async Task Only_the_app_and_the_website_may_call_the_api(string origin, bool allowed)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/me");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");
        var response = await _factory.CreateClient().SendAsync(request);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    public void Dispose() => _factory.Dispose();
}
