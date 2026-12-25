using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api;

/// <summary>Gives EF tooling a relational provider without requiring a live local SQL Server.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ResolveItDbContext>
{
    public ResolveItDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__ResolveIt")
            ?? "Server=MAHASWETASAHA;Database=ResolveIT_DB;Integrated Security=True;TrustServerCertificate=True;Encrypt=False";
        var options = new DbContextOptionsBuilder<ResolveItDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly("ResolveIT.Infrastructure"))
            .Options;
        return new ResolveItDbContext(options);
    }
}
