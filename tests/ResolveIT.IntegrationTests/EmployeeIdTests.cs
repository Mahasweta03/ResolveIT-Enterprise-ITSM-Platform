using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ResolveIT.IntegrationTests;

public sealed class EmployeeIdTests : IDisposable
{
    private readonly TestApplicationFactory _factory = new();

    [Fact]
    public async Task Employee_ids_are_assigned_and_nobody_can_choose_or_change_them()
    {
        var admin = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { email = "admin@resolveit.local", password = "ResolveIT_Test_Admin_123!" })).StatusCode);

        async Task<JsonElement> CreateAsync()
        {
            var response = await admin.PostAsJsonAsync("/api/users", new { displayName = "New Person", email = $"{Guid.NewGuid():N}@resolveit.local", role = "Requester", employeeId = "CHOSEN", onboardingMethod = "temporaryPassword" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        var first = await CreateAsync();
        var second = await CreateAsync();
        var employeeId = first.GetProperty("employeeId").GetString();
        Assert.Matches("^EMP-[0-9]+$", employeeId);
        Assert.Matches("^EMP-[0-9]+$", second.GetProperty("employeeId").GetString());
        Assert.NotEqual(employeeId, second.GetProperty("employeeId").GetString());

        var person = _factory.CreateClient();
        await person.PostAsJsonAsync("/api/auth/login", new { email = first.GetProperty("email").GetString(), password = first.GetProperty("temporaryPassword").GetString() });
        var profile = await person.PutAsJsonAsync("/api/auth/profile", new { displayName = "Renamed", employeeId = "CHANGED" });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var me = await person.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Renamed", me.GetProperty("displayName").GetString());
        Assert.Equal(employeeId, me.GetProperty("employeeId").GetString());

        var id = first.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/users/{id}", new { displayName = "Edited", isActive = true, employeeId = "CHANGED" })).StatusCode);
        var users = await admin.GetFromJsonAsync<JsonElement>("/api/users");
        Assert.Equal(employeeId, users.EnumerateArray().Single(user => user.GetProperty("id").GetString() == id).GetProperty("employeeId").GetString());
    }

    public void Dispose() => _factory.Dispose();
}
