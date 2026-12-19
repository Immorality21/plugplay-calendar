using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlugPlay.Infrastructure.Identity;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Registers persistence and tenant resolution. Both the API and the Blazor
    /// dashboard call this, so the tenant filter behaves identically in each.</summary>
    public static IServiceCollection AddPlugPlayPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);

        // One instance per request, written by the tenant-resolution middleware and read
        // by the DbContext's query filters. Registered under both types so a handler can
        // write it while everything else only sees the read-only view.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
            }));

        return services;
    }

    /// <summary>Adds ASP.NET Core Identity backed by the shared context.</summary>
    /// <remarks>
    /// Stops at the core services on purpose: SignInManager and the cookie handlers live
    /// in the ASP.NET Core shared framework, and pulling that in here would make the
    /// infrastructure project unusable from a worker or a console tool. Web hosts chain
    /// <c>.AddSignInManager().AddDefaultTokenProviders()</c> onto the returned builder.
    /// </remarks>
    public static IdentityBuilder AddPlugPlayIdentityCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services
            .AddIdentityCore<AppUser>(options =>
            {
                options.SignIn.RequireConfirmedAccount = true;
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 10;
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<AppDbContext>();
    }
}
