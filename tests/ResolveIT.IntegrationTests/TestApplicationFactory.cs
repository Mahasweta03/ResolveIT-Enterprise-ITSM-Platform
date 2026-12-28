using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.IntegrationTests;

public sealed class TestApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _database = $"ResolveIt-{Guid.NewGuid():N}";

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
        // Test classes run in parallel. With one shared database they would count each other's rows.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ResolveItDbContext>>();
            services.AddDbContext<ResolveItDbContext>(options => options.UseInMemoryDatabase(_database));
        });
    }
}
