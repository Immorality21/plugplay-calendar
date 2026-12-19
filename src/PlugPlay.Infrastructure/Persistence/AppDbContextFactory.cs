using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Infrastructure.Persistence;

/// <summary>Used by <c>dotnet ef</c> at design time only. It runs with
/// <see cref="SystemTenantContext"/> because migrations are not scoped to a tenant, and
/// it never needs a reachable database — only a provider to generate SQL against.</summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("PLUGPLAY_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=plugplay;Username=plugplay;Password=plugplay";

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;

        return new AppDbContext(options, new SystemTenantContext());
    }
}
