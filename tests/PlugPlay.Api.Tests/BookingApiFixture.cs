using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using PlugPlay.Api.Features.Tenancy;
using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;
using Testcontainers.PostgreSql;

namespace PlugPlay.Api.Tests;

/// <summary>Runs the API against a throwaway Postgres container.</summary>
/// <remarks>
/// A real database, not an in-memory provider. The behaviour most worth testing here is
/// the exclusion constraint, which only exists in Postgres: against the in-memory provider
/// every one of these tests would pass while the product was still double-booking.
/// <para>
/// A container per run rather than the compose stack, so the tests pass on a clean
/// checkout and in CI without anyone remembering to start anything first.
/// </para>
/// </remarks>
public sealed class BookingApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("plugplay_test")
        .WithUsername("plugplay")
        .WithPassword("plugplay")
        .Build();

    /// <summary>A salon that is open 09:00-17:00 on weekdays, with one 30-minute service
    /// and two members of staff.</summary>
    public static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid ServiceId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static readonly Guid MariaId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly Guid JoranId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public const string TimeZoneId = "Europe/Amsterdam";

    public const string InstalledOrigin = "https://salon-maria.nl";

    public string WidgetKeyValue { get; private set; } = string.Empty;

    /// <summary>A second, unrelated business. Without one in the database, a test that
    /// asserts a key sees only its own rows passes for the wrong reason: there is nothing
    /// else there to leak.</summary>
    public static readonly Guid RivalTenantId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static readonly Guid RivalServiceId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static readonly Guid RivalResourceId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    public const string RivalServiceName = "Beard trim";

    public string RivalKeyValue { get; private set; } = string.Empty;

    /// <summary>The clock the API sees. Fixed well before the fixture's booking dates so
    /// the minimum-notice rule never makes these tests depend on the real date.</summary>
    public static readonly DateTimeOffset Now = new(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);

    Task IAsyncLifetime.InitializeAsync() => InitialiseCoreAsync();

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private async Task InitialiseCoreAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // The real migrations, including the hand-written exclusion constraint.
        // EnsureCreated would skip it and quietly invalidate the concurrency tests.
        await db.Database.MigrateAsync();

        await SeedAsync(db);
    }

    public override async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(Environments.Development);

        builder.ConfigureServices(services =>
        {
            // Point the context at the throwaway container by replacing its registration
            // outright. Overriding ConnectionStrings:Postgres through configuration looks
            // tidier but loses to appsettings.Development.json here, which silently sends
            // the whole suite at the local compose database instead -- tests that pass
            // against data someone left lying around, and fail on a clean machine.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.AddDbContext<AppDbContext>(options => options
                .UseNpgsql(_postgres.GetConnectionString(), npgsql =>
                    npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));

            // Freeze time so slot arithmetic and the minimum-notice rule are deterministic.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FrozenClock(Now));
        });
    }

    private async Task SeedAsync(AppDbContext db)
    {
        db.Add(new Tenant
        {
            Id = TenantId,
            Name = "Salon Maria",
            Slug = "salon-maria",
            TimeZoneId = TimeZoneId,
        });

        db.Add(new Service
        {
            Id = ServiceId,
            TenantId = TenantId,
            Name = "Cut and blow-dry",
            Duration = TimeSpan.FromMinutes(30),
        });

        foreach (var (id, name) in new[] { (MariaId, "Maria"), (JoranId, "Joran") })
        {
            db.Add(new Resource { Id = id, TenantId = TenantId, Name = name });

            foreach (var day in new[]
                     {
                         DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                         DayOfWeek.Thursday, DayOfWeek.Friday,
                     })
            {
                db.Add(new OpeningHours
                {
                    TenantId = TenantId,
                    ResourceId = id,
                    DayOfWeek = day,
                    StartTime = new TimeOnly(9, 0),
                    EndTime = new TimeOnly(17, 0),
                });
            }
        }

        WidgetKeyValue = PublishableKey.Create(live: false);

        db.Add(new WidgetKey
        {
            TenantId = TenantId,
            Key = WidgetKeyValue,
            AllowedOrigins = [InstalledOrigin],
        });

        SeedRival(db);

        await db.SaveChangesAsync();
    }

    /// <summary>A competing salon with its own service, staff, hours and key.</summary>
    private void SeedRival(AppDbContext db)
    {
        db.Add(new Tenant
        {
            Id = RivalTenantId,
            Name = "Barber Bob",
            Slug = "barber-bob",
            TimeZoneId = TimeZoneId,
        });

        db.Add(new Service
        {
            Id = RivalServiceId,
            TenantId = RivalTenantId,
            Name = RivalServiceName,
            Duration = TimeSpan.FromMinutes(20),
        });

        db.Add(new Resource { Id = RivalResourceId, TenantId = RivalTenantId, Name = "Bob" });

        foreach (var day in new[]
                 {
                     DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                     DayOfWeek.Thursday, DayOfWeek.Friday,
                 })
        {
            db.Add(new OpeningHours
            {
                TenantId = RivalTenantId,
                ResourceId = RivalResourceId,
                DayOfWeek = day,
                StartTime = new TimeOnly(9, 0),
                EndTime = new TimeOnly(17, 0),
            });
        }

        RivalKeyValue = PublishableKey.Create(live: false);

        db.Add(new WidgetKey
        {
            TenantId = RivalTenantId,
            Key = RivalKeyValue,
            AllowedOrigins = [InstalledOrigin],
        });
    }

    /// <summary>A client carrying the fixture's key and a registered Origin, which is what
    /// the widget on the salon's own site looks like.</summary>
    public HttpClient CreateWidgetClient(string? key = null, string? origin = InstalledOrigin)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(WidgetKeyFilter.HeaderName, key ?? WidgetKeyValue);

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add("Origin", origin);
        }

        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    /// <summary>Opens a scope on the test database, for arranging rows directly or
    /// asserting on what the API actually wrote.</summary>
    public AsyncServiceScope CreateDbScope() => Services.CreateAsyncScope();

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
