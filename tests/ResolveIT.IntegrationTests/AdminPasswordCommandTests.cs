using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ResolveIT.Api;
using ResolveIT.Domain.Entities;

namespace ResolveIT.IntegrationTests;

public sealed class AdminPasswordCommandTests(TestApplicationFactory factory) : IClassFixture<TestApplicationFactory>
{
    private const string Email = "admin@resolveit.local";
    private const string Old = "ResolveIT_Test_Admin_123!";
    private const string New = "Another_Test_Admin_456!";

    [Fact]
    public async Task Reset_unlocks_the_admin_and_keeps_the_password_rules()
    {
        var client = factory.CreateClient();
        async Task<HttpStatusCode> LoginAsync(string password) =>
            (await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password })).StatusCode;

        for (var attempt = 0; attempt < 5; attempt++) Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync("Wrong_Password_1!"));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(Old)); // Locked.

        await Assert.ThrowsAsync<InvalidOperationException>(() => AdminPasswordCommand.RunAsync(factory.Services, Email, "short"));
        await AdminPasswordCommand.RunAsync(factory.Services, Email, New);
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(New));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(Old));
    }

    [Fact]
    public async Task Reset_is_only_for_administrators()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True((await users.CreateAsync(new() { UserName = "plain@test.local", Email = "plain@test.local", DisplayName = "Plain" }, Old)).Succeeded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AdminPasswordCommand.RunAsync(factory.Services, "plain@test.local", New));
        await Assert.ThrowsAsync<InvalidOperationException>(() => AdminPasswordCommand.RunAsync(factory.Services, "nobody@test.local", New));
    }
}
