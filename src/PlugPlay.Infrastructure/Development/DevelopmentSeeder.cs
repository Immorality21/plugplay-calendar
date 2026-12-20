using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Infrastructure.Development;

/// <summary>Puts one plausible salon into a development database.</summary>
/// <remarks>
/// Without this, a clean checkout has a correct schema and nothing to look at: no tenant,
/// so no key, so every public endpoint answers 401 and the widget cannot render its first
/// screen. Run it with <c>dotnet run --project src/PlugPlay.Api -- --seed</c>.
/// <para>
/// Not an EF <c>HasData</c> seed. That bakes rows into the migration and therefore into
/// every environment the migration is applied to, including production, which is not where
/// a fictional hairdresser belongs.
/// </para>
/// </remarks>
public static class DevelopmentSeeder
{
    public const string Slug = "salon-maria";

    public const string TimeZoneId = "Europe/Amsterdam";

    /// <summary>What a run left behind, for a person to read or a test to drive from.</summary>
    /// <remarks>
    /// The dates are returned rather than written down somewhere, because they move: both
    /// are computed from the day the seed ran. A test that needs a day with no times, or one
    /// with no afternoon, has to be told which day that is instead of hard-coding a date that
    /// stops being true tomorrow.
    /// </remarks>
    public sealed record SeedResult(string Key, DateOnly? ClosedDate, DateOnly? ShortenedDate);

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    /// <param name="key">
    /// The publishable key to give the salon, or null to generate one. Supplying it is for
    /// Compose, where the API and the demo site are started together and neither can read
    /// what the other printed: both are handed the same key instead. Development only, and
    /// the value is public by design, so this is not a secret being passed around.
    /// </param>
    public static async Task<SeedResult> RunAsync(
        IServiceProvider services,
        bool fresh,
        string? key = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (key is not null && !IsWellFormedTestKey(key))
        {
            throw new ArgumentException(
                $"'{key}' is not a test publishable key. Expected {PublishableKey.TestPrefix} "
                + "followed by 24 characters from the key alphabet.",
                nameof(key));
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.MigrateAsync(ct);

        // Filters are bypassed throughout: this runs with no tenant established, because
        // it is the thing that creates one.
        var existing = await db.Set<Tenant>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Slug == Slug, ct);

        if (existing is not null)
        {
            if (!fresh)
            {
                // Idempotent by default, so re-running after a code change is harmless and
                // does not quietly produce a second salon.
                var existingKey = await db.Set<WidgetKey>()
                    .IgnoreQueryFilters()
                    .Where(k => k.TenantId == existing.Id && k.RevokedAt == null)
                    .Select(k => k.Key)
                    .FirstAsync(ct);

                // Read the closure back rather than recomputing it. This salon was seeded on
                // some earlier day, so today's arithmetic would name a different date than
                // the one sitting in the table.
                var closure = await db.Set<TimeOff>()
                    .IgnoreQueryFilters()
                    .Where(t => t.TenantId == existing.Id && t.ResourceId == null)
                    .OrderBy(t => t.StartUtc)
                    .Select(t => (DateTimeOffset?)t.StartUtc)
                    .FirstOrDefaultAsync(ct);

                var shortening = await db.Set<TimeOff>()
                    .IgnoreQueryFilters()
                    .Where(t => t.TenantId == existing.Id && t.ResourceId != null)
                    .OrderBy(t => t.StartUtc)
                    .Select(t => (DateTimeOffset?)t.StartUtc)
                    .FirstOrDefaultAsync(ct);

                return new SeedResult(
                    existingKey,
                    closure is null ? null : Zone.ToLocalDate(closure.Value),
                    shortening is null ? null : Zone.ToLocalDate(shortening.Value));
            }

            // One statement removes the tenant and everything belonging to it: every
            // tenant-scoped table has a cascading foreign key to Tenants, so the database
            // does the rest. The cascade reaches Bookings even though Bookings keeps a
            // Restrict rule on its staff member, because by the time that rule is checked
            // the booking rows are already gone. Postgres allows the two paths; SQL Server
            // would refuse to create them.
            await db.Set<Tenant>().IgnoreQueryFilters()
                .Where(t => t.Id == existing.Id)
                .ExecuteDeleteAsync(ct);
        }

        return await CreateAsync(db, key, ct);
    }

    private static async Task<SeedResult> CreateAsync(AppDbContext db, string? requestedKey, CancellationToken ct)
    {
        var tenant = new Tenant
        {
            Name = "Salon Maria",
            Slug = Slug,
            TimeZoneId = TimeZoneId,
            ContactEmail = "hallo@salon-maria.test",
        };
        db.Add(tenant);

        var maria = new Resource { TenantId = tenant.Id, Name = "Maria" };
        var joran = new Resource { TenantId = tenant.Id, Name = "Joran" };
        db.Add(maria);
        db.Add(joran);

        db.AddRange(
            new Service
            {
                TenantId = tenant.Id,
                Name = "Cut and blow-dry",
                Description = "Wash, cut and finish.",
                Duration = TimeSpan.FromMinutes(30),
                Color = "#4f46e5",
                SortOrder = 1,
            },
            new Service
            {
                TenantId = tenant.Id,
                Name = "Colour and cut",
                Description = "Full colour with a cut and finish.",
                Duration = TimeSpan.FromMinutes(90),
                // Colour needs mixing beforehand and the chair cleaning after, which is
                // what makes this service worth seeding: it exercises buffers.
                BufferBefore = TimeSpan.FromMinutes(10),
                BufferAfter = TimeSpan.FromMinutes(15),
                Color = "#b45309",
                SortOrder = 2,
            },
            new Service
            {
                TenantId = tenant.Id,
                Name = "Fringe trim",
                Description = "In and out.",
                Duration = TimeSpan.FromMinutes(15),
                Color = "#0f766e",
                SortOrder = 3,
            });

        foreach (var staff in new[] { maria, joran })
        {
            // Monday to Friday as two windows, closed over lunch. A split day is the case
            // a single open/close pair cannot express, so the seed includes one.
            foreach (var day in new[]
                     {
                         DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                         DayOfWeek.Thursday, DayOfWeek.Friday,
                     })
            {
                db.Add(Hours(tenant.Id, staff.Id, day, new TimeOnly(9, 0), new TimeOnly(12, 30)));
                db.Add(Hours(tenant.Id, staff.Id, day, new TimeOnly(13, 30), new TimeOnly(17, 30)));
            }

            db.Add(Hours(tenant.Id, staff.Id, DayOfWeek.Saturday, new TimeOnly(9, 0), new TimeOnly(16, 0)));
        }

        // Opening hours say "every Friday". Time off is what says "except this one", and
        // the table was seeded empty until now, so nothing a developer could see on screen
        // had ever been through that branch of the availability query.
        //
        // Both dates are relative to the day this runs. A fixed date would read better in a
        // demo, but the widget shows seven days from today, so a seeded Christmas would be
        // invisible for eleven months of the year and useless to a test for all twelve.
        var closed = NextOpenDay(Zone.ToLocalDate(DateTimeOffset.UtcNow).AddDays(2));
        var shortened = NextOpenDay(closed.AddDays(1));

        // A null resource closes the salon, not one chair. This is the row that makes a day
        // in the week strip offer nothing at all.
        db.Add(new TimeOff
        {
            TenantId = tenant.Id,
            StartUtc = Zone.ToInstant(closed, TimeOnly.MinValue),
            EndUtc = Zone.ToInstant(closed.AddDays(1), TimeOnly.MinValue),
            Reason = "Public holiday",
        });

        // The other branch of the same query, one row per resource, and a hole in the middle
        // of a day rather than the whole of one: that afternoon offers nothing, the morning
        // is unchanged.
        //
        // Both are out on the same afternoon on purpose. A service here can be performed by
        // anyone, so one chair being away changes no answer the public endpoint gives while
        // the other chair still covers those hours. Staggering the two would exercise the
        // branch and leave nothing to see, which is the state this seed was already in.
        foreach (var (staff, reason) in new[] { (maria, "Dentist"), (joran, "Course" ) })
        {
            db.Add(new TimeOff
            {
                TenantId = tenant.Id,
                ResourceId = staff.Id,
                StartUtc = Zone.ToInstant(shortened, new TimeOnly(13, 30)),
                EndUtc = Zone.ToInstant(shortened, new TimeOnly(17, 30)),
                Reason = reason,
            });
        }

        var key = new WidgetKey
        {
            TenantId = tenant.Id,
            Key = requestedKey ?? PublishableKey.Create(live: false),
            AllowedOrigins =
            [
                // Vite dev server and its preview build, plus a plain static server, so
                // the phase 4 harness works however it is being served.
                "http://localhost:5173",
                "http://localhost:4173",
                "http://localhost:8080",

                // The phase 5 demo site and the preview tool, which are one application.
                // Without this the widget renders and its first call gets a 403, which
                // looks like a broken widget rather than a missing origin.
                "http://localhost:5090",
            ],
        };
        db.Add(key);

        await db.SaveChangesAsync(ct);

        return new SeedResult(key.Key, closed, shortened);
    }

    /// <summary>Whether a supplied key could have come out of <see cref="PublishableKey"/>.</summary>
    /// <remarks>
    /// Not a security check: the key is public and this only runs in Development. It is
    /// here so that a typo in a Compose file fails at seed time with a sentence about the
    /// key, rather than later as a 401 from the widget that looks like something else.
    /// </remarks>
    private static bool IsWellFormedTestKey(string key) =>
        key.StartsWith(PublishableKey.TestPrefix, StringComparison.Ordinal)
        && key.Length == PublishableKey.TestPrefix.Length + 24
        && key.AsSpan(PublishableKey.TestPrefix.Length).ToString().All(char.IsAsciiLetterOrDigit);

    /// <summary>The first day from <paramref name="from"/> that the salon opens at all.</summary>
    /// <remarks>
    /// Sunday is the only day with no opening hours, so a closure landing on one would prove
    /// nothing: that day already shows no times.
    /// </remarks>
    private static DateOnly NextOpenDay(DateOnly from)
    {
        var day = from;

        while (day.DayOfWeek == DayOfWeek.Sunday)
        {
            day = day.AddDays(1);
        }

        return day;
    }

    private static OpeningHours Hours(Guid tenantId, Guid resourceId, DayOfWeek day, TimeOnly from, TimeOnly to) =>
        new()
        {
            TenantId = tenantId,
            ResourceId = resourceId,
            DayOfWeek = day,
            StartTime = from,
            EndTime = to,
        };
}
