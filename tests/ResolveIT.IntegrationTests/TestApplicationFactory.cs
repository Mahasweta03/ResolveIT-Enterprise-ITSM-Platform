using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ResolveIT.IntegrationTests;

public sealed class TestApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:Key", "ResolveIT-test-signing-key-at-least-32-bytes");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ResolveIt"] = "InMemory",
                ["Jwt:Key"] = "ResolveIT-test-signing-key-at-least-32-bytes",
                ["SeedAdmin:Email"] = "admin@resolveit.local",
                ["SeedAdmin:Password"] = "ResolveIT_Test_Admin_123!"
            }));
    }
}
