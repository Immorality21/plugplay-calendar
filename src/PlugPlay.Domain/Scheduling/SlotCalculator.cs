using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>Turns opening hours, buffers and existing bookings into the list of start
/// times a customer may choose.</summary>
/// <remarks>
/// This is the one piece of logic the whole product rests on, so it is deliberately a
/// pure static function over in-memory data: no database, no clock, no time zone
/// ambient state. Everything it decides can be reproduced in a unit test.
/// <para>
/// It answers "what may be offered". It is not the authority on "what may be committed":
/// two customers can both be shown 14:00 and both press book. That race is settled by
/// the exclusion constraint in Postgres, not here.
/// </para>
/// </remarks>
public static class SlotCalculator
{
    public static IReadOnlyList<AvailabilitySlot> Calculate(AvailabilityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ServiceDuration <= TimeSpan.Zero)
        {
            throw new ArgumentException("Service duration must be positive.", nameof(request));
        }

        if (request.SlotInterval <= TimeSpan.Zero)
        {
            throw new ArgumentException("Slot interval must be positive.", nameof(request));
        }

        if (request.ToDate < request.FromDate)
        {
            return [];
        }

        var earliestStart = request.NowUtc + request.MinimumNotice;

        // Keyed by start instant so one 14:00 offered by several stylists collapses into
        // a single slot the widget can render.
        var byStart = new SortedDictionary<DateTimeOffset, List<Guid>>();

        foreach (var resource in request.Resources)
        {
            foreach (var window in EnumerateWindows(request, resource))
            {
                AddSlotsInWindow(request, resource, window, earliestStart, byStart);
            }
        }

        return [.. byStart.Select(entry => new AvailabilitySlot
        {
            StartUtc = entry.Key,
            EndUtc = entry.Key + request.ServiceDuration,
            ResourceIds = entry.Value,
        })];
    }

    /// <summary>Projects the recurring weekly windows onto the requested date range,
    /// resolving each to a concrete instant range in the tenant's time zone.</summary>
    private static IEnumerable<Period> EnumerateWindows(AvailabilityRequest request, ResourceAvailability resource)
    {
        for (var date = request.FromDate; date <= request.ToDate; date = date.AddDays(1))
        {
            foreach (var window in resource.Windows)
            {
                if (window.Day != date.DayOfWeek)
                {
                    continue;
                }

                var start = request.TimeZone.ToInstant(date, window.Start);

                // End at or before start means the window crosses midnight (20:00-02:00).
                var endDate = window.End <= window.Start ? date.AddDays(1) : date;
                var end = request.TimeZone.ToInstant(endDate, window.End);

                if (end > start)
                {
                    yield return new Period(start, end);
                }
            }
        }
    }

    private static void AddSlotsInWindow(
        AvailabilityRequest request,
        ResourceAvailability resource,
        Period window,
        DateTimeOffset earliestStart,
        SortedDictionary<DateTimeOffset, List<Guid>> byStart)
    {
        // Candidate starts are anchored to the window's own opening time, not to midnight,
        // so a shop opening at 09:10 offers 09:10 rather than 09:15.
        for (var start = window.Start; start + request.ServiceDuration <= window.End; start += request.SlotInterval)
        {
            if (start < earliestStart)
            {
                continue;
            }

            var appointment = new Period(start, start + request.ServiceDuration);

            // Buffers may fall outside opening hours — a stylist tidying up after close is
            // normal — but they must not collide with anything already on the calendar.
            var blocked = appointment.Expand(request.BufferBefore, request.BufferAfter);

            if (OverlapsAnything(resource.Busy, blocked))
            {
                continue;
            }

            if (!byStart.TryGetValue(start, out var resources))
            {
                resources = [];
                byStart[start] = resources;
            }

            resources.Add(resource.ResourceId);
        }
    }

    private static bool OverlapsAnything(IReadOnlyList<Period> busy, Period candidate)
    {
        for (var i = 0; i < busy.Count; i++)
        {
            if (busy[i].Overlaps(candidate))
            {
                return true;
            }
        }

        return false;
    }
}
