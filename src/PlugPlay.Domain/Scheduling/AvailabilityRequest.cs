using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>Everything <see cref="SlotCalculator"/> needs, already loaded. The calculator
/// takes no repository and does no I/O, so the whole availability rulebook is testable
/// in memory and cannot accidentally issue a query per candidate slot.</summary>
public sealed record AvailabilityRequest
{
    /// <summary>First tenant-local date to search, inclusive.</summary>
    public required DateOnly FromDate { get; init; }

    /// <summary>Last tenant-local date to search, inclusive.</summary>
    public required DateOnly ToDate { get; init; }

    public required TimeZoneInfo TimeZone { get; init; }

    /// <summary>Length of the appointment itself, excluding buffers.</summary>
    public required TimeSpan ServiceDuration { get; init; }

    public TimeSpan BufferBefore { get; init; } = TimeSpan.Zero;

    public TimeSpan BufferAfter { get; init; } = TimeSpan.Zero;

    /// <summary>Spacing of candidate start times. 15 minutes gives "09:00, 09:15, 09:30";
    /// set it equal to the duration for strictly back-to-back slots.</summary>
    public TimeSpan SlotInterval { get; init; } = TimeSpan.FromMinutes(15);

    public required DateTimeOffset NowUtc { get; init; }

    /// <summary>How far ahead a customer must book. Stops someone reserving a haircut
    /// for three minutes from now.</summary>
    public TimeSpan MinimumNotice { get; init; } = TimeSpan.FromHours(2);

    public required IReadOnlyList<ResourceAvailability> Resources { get; init; }
}

/// <summary>One resource's bookable windows and the time already taken on it.</summary>
public sealed record ResourceAvailability
{
    public required Guid ResourceId { get; init; }

    /// <summary>Recurring weekly windows in tenant-local time.</summary>
    public required IReadOnlyList<WeeklyWindow> Windows { get; init; }

    /// <summary>Occupied periods: existing bookings expanded by their own buffers, plus
    /// time off.</summary>
    public required IReadOnlyList<Period> Busy { get; init; }
}

/// <summary>A recurring window of bookable wall-clock time. When <see cref="End"/> is at
/// or before <see cref="Start"/> the window runs past midnight into the next day, which
/// is how a late-night venue's 20:00-02:00 shift is expressed.</summary>
public readonly record struct WeeklyWindow(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <summary>A start time the customer can pick, and who can serve it.</summary>
public sealed record AvailabilitySlot
{
    public required DateTimeOffset StartUtc { get; init; }

    public required DateTimeOffset EndUtc { get; init; }

    /// <summary>Staff free at this instant. More than one means the widget can offer "no
    /// preference" and let the API pick.</summary>
    public required IReadOnlyList<Guid> ResourceIds { get; init; }
}
