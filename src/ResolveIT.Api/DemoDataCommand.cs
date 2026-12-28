using Microsoft.EntityFrameworkCore;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Demo;

namespace ResolveIT.Api;

/// <summary>
/// "--seed-demo-data NAME" and "--remove-demo-data NAME" change the demo incidents in the database NAME and then exit.
/// Without these arguments the application never writes demo data.
/// </summary>
public sealed class DemoDataCommand
{
    private bool _remove;

    /// <summary>Returns null when the arguments ask for something else. Throws before the database is touched if demo data is not allowed.</summary>
    public static DemoDataCommand? Parse(string[] args, WebApplication app)
    {
        var index = Array.FindIndex(args, arg => arg is "--seed-demo-data" or "--remove-demo-data");
        if (index < 0) return null;
        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().Database;
        var refusal = DemoDataSeeder.GetRefusal(app.Environment.IsDevelopment(),
            database.IsRelational() ? database.GetDbConnection().Database : null, args.ElementAtOrDefault(index + 1));
        return refusal is null ? new() { _remove = args[index] == "--remove-demo-data" } : throw new InvalidOperationException(refusal);
    }

    public async Task RunAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var seeder = new DemoDataSeeder(scope.ServiceProvider.GetRequiredService<ResolveItDbContext>());
        Console.WriteLine(_remove ? $"Removed {await seeder.RemoveAsync()} demo incidents." : $"Added {await seeder.SeedAsync()} demo incidents.");
    }
}
