using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Common;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;

namespace PlugPlay.Api.Features.Availability;

/// <summary>Loads everything <see cref="SlotCalculator"/> needs and runs it.</summary>
/// <remarks>
/// Both the availability endpoint and the booking endpoint go through here. If they each
/// assembled their own inputs they would eventually disagree, and the way that failure
/// shows up is a slot the widget offered being refused on submit, which looks like a bug
/// to the customer rather than a race.
/// </remarks>
public sealed class AvailabilityQuery(AppDbContext db, TimeProvider clock)
{
    /// <summary>Longest range a single request may ask for. Without a cap, one request can
    /// make the server generate years of slots.</summary>
    public const int MaxRangeDays = 62;

    public async Task<AvailabilityResult> RunAsync(
        Guid serviceId,
        DateOnly fromDate,
        DateOnly toDate,
        Guid? resourceId,
        CancellationToken ct)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException(
                "No tenant in scope. The widget key filter should have established one.");

        var service = await db.Set<Service>().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, ct);

        if (service is null)
        {
            return AvailabilityResult.ServiceNotFound();
        }

        var zone = ResolveZone(tenant.TimeZoneId);

        // Staff who can take this booking. Phase 2 cut the staff-to-service matrix, so
        // every active member of staff is a candidate.
        var resources = await db.Set<Resource>().AsNoTracking()
            .Where(r => r.IsActive && (resourceId == null || r.Id == resourceId))
            .Select(r => new { r.Id, r.Name })
            .ToListAsync(ct);

        if (resources.Count == 0)
        {
            return new AvailabilityResult(tenant, service, zone, [], new Dictionary<Guid, string>());
        }

        var resourceIds = resources.Select(r => r.Id).ToList();

        // The window to load busy time for: the requested days in local time, widened by
        // the buffers, since a booking just outside the window can still block a slot
        // inside it through its prep or teardown time.
        var windowStart = zone.ToInstant(fromDate, TimeOnly.MinValue) - service.BufferBefore;
        var windowEnd = zone.ToInstant(toDate.AddDays(1), TimeOnly.MinValue) + service.BufferAfter;

        // A null ResourceId on opening hours means the window applies shop-wide.
        var hours = await db.Set<OpeningHours>().AsNoTracking()
            .Where(o => o.ResourceId == null || resourceIds.Contains(o.ResourceId.Value))
            .Select(o => new { o.ResourceId, o.DayOfWeek, o.StartTime, o.EndTime })
            .ToListAsync(ct);

        var bookings = await db.Set<Booking>().AsNoTracking()
            .Where(b => resourceIds.Contains(b.ResourceId)
                        && Booking.BlockingStatuses.Contains(b.Status)
                        && b.BlockedStartUtc < windowEnd
                        && b.BlockedEndUtc > windowStart)
            .Select(b => new { b.ResourceId, b.BlockedStartUtc, b.BlockedEndUtc })
            .ToListAsync(ct);

        var timeOff = await db.Set<TimeOff>().AsNoTracking()
            .Where(t => (t.ResourceId == null || resourceIds.Contains(t.ResourceId.Value))
                        && t.StartUtc < windowEnd
                        && t.EndUtc > windowStart)
            .Select(t => new { t.ResourceId, t.StartUtc, t.EndUtc })
            .ToListAsync(ct);

        var perResource = resources.Select(resource =>
        {
            var windows = hours
                .Where(h => h.ResourceId is null || h.ResourceId == resource.Id)
                .Select(h => new WeeklyWindow(h.DayOfWeek, h.StartTime, h.EndTime))
                .ToList();

            var busy = bookings
                .Where(b => b.ResourceId == resource.Id)
                .Select(b => new Period(b.BlockedStartUtc, b.BlockedEndUtc))
                .Concat(timeOff
                    .Where(t => t.ResourceId is null || t.ResourceId == resource.Id)
                    .Select(t => new Period(t.StartUtc, t.EndUtc)))
                .ToList();

            return new ResourceAvailability
            {
                ResourceId = resource.Id,
                Windows = windows,
                Busy = busy,
            };
        }).ToList();

        var slots = SlotCalculator.Calculate(new AvailabilityRequest
        {
            FromDate = fromDate,
            ToDate = toDate,
            TimeZone = zone,
            ServiceDuration = service.Duration,
            BufferBefore = service.BufferBefore,
            BufferAfter = service.BufferAfter,
            NowUtc = clock.GetUtcNow(),
            Resources = perResource,
        });

        return new AvailabilityResult(tenant, service, zone, slots,
            resources.ToDictionary(r => r.Id, r => r.Name));
    }

    /// <summary>Falls back to UTC rather than throwing. A tenant row with a zone id this
    /// machine does not recognise should degrade to wrong-looking opening hours, not a
    /// 500 on every availability request.</summary>
    private static TimeZoneInfo ResolveZone(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

/// <summary>Outcome of an availability run: either the slots, or the fact that the
/// requested service does not exist.</summary>
public sealed record AvailabilityResult
{
    private AvailabilityResult() { }

    public AvailabilityResult(
        Tenant tenant,
        Service service,
        TimeZoneInfo zone,
        IReadOnlyList<AvailabilitySlot> slots,
        IReadOnlyDictionary<Guid, string> resourceNames)
    {
        Tenant = tenant;
        Service = service;
        Zone = zone;
        Slots = slots;
        ResourceNames = resourceNames;
    }

    public bool Found => Service is not null;

    public Tenant? Tenant { get; private init; }

    public Service? Service { get; private init; }

    public TimeZoneInfo? Zone { get; private init; }

    public IReadOnlyList<AvailabilitySlot> Slots { get; private init; } = [];

    public IReadOnlyDictionary<Guid, string> ResourceNames { get; private init; }
        = new Dictionary<Guid, string>();

    public static AvailabilityResult ServiceNotFound() => new();
}
