using PlugPlay.Domain.Scheduling;

namespace PlugPlay.Domain.Tests.Scheduling;

/// <summary>Covers the two days a year on which local wall-clock time is not a function
/// of the instant. These are the cases that make a booking system offer an hour that
/// does not exist, or quietly double-book the repeated hour in autumn.</summary>
public class DaylightSavingTests
{
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private static readonly Guid Stylist = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>Clocks go forward: 02:00 CET jumps straight to 03:00 CEST.</summary>
    private static readonly DateOnly SpringForward = new(2026, 3, 29);

    /// <summary>Clocks go back: 03:00 CEST returns to 02:00 CET, so 02:00-03:00 runs twice.</summary>
    private static readonly DateOnly FallBack = new(2026, 10, 25);

    [Fact]
    public void Local_opening_time_resolves_to_summer_offset_after_the_spring_transition()
    {
        // 09:00 is after the 02:00 jump, so the shop opens at 09:00 CEST = 07:00 UTC.
        var instant = Amsterdam.ToInstant(SpringForward, new TimeOnly(9, 0));

        Assert.Equal(new DateTimeOffset(2026, 3, 29, 7, 0, 0, TimeSpan.Zero), instant.ToUniversalTime());
    }

    [Fact]
    public void A_wall_clock_time_that_does_not_exist_rolls_forward_to_the_first_that_does()
    {
        // 02:30 never happens on this date. Rather than throwing, opening rolls to 03:00
        // CEST (01:00 UTC) so an early shift still opens on transition day.
        var instant = Amsterdam.ToInstant(SpringForward, new TimeOnly(2, 30));

        Assert.Equal(new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero), instant.ToUniversalTime());
    }

    [Fact]
    public void A_repeated_wall_clock_time_resolves_to_its_first_occurrence()
    {
        // 02:30 happens twice: once at 00:30 UTC (CEST) and again at 01:30 UTC (CET).
        // A rota saying "02:30" means the first one.
        var instant = Amsterdam.ToInstant(FallBack, new TimeOnly(2, 30));

        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), instant.ToUniversalTime());
    }

    [Fact]
    public void Opening_hours_keep_their_local_length_across_the_spring_transition()
    {
        // The transition happens at 02:00, well before opening, so 09:00-17:00 is still
        // eight local hours and must yield the same slots as any other Sunday. Storing a
        // fixed UTC offset per tenant instead of a zone id is what breaks this.
        var onTransitionDay = Calculate(SpringForward);
        var onOrdinarySunday = Calculate(SpringForward.AddDays(7));

        Assert.Equal(onOrdinarySunday.Count, onTransitionDay.Count);
        Assert.Equal(16, onTransitionDay.Count);

        // Same local opening time, one hour apart in UTC terms is *not* expected here:
        // both dates are in summer time, so both open at 07:00 UTC.
        Assert.Equal(
            new DateTimeOffset(2026, 3, 29, 7, 0, 0, TimeSpan.Zero),
            onTransitionDay[0].StartUtc.ToUniversalTime());
    }

    [Fact]
    public void A_window_spanning_the_spring_transition_loses_the_hour_that_does_not_exist()
    {
        // A 24-hour venue open 00:00-06:00 on transition day has only five real hours:
        // 00:00, 01:00, then the clock jumps to 03:00.
        var result = SlotCalculator.Calculate(new AvailabilityRequest
        {
            FromDate = SpringForward,
            ToDate = SpringForward,
            TimeZone = Amsterdam,
            ServiceDuration = TimeSpan.FromHours(1),
            SlotInterval = TimeSpan.FromHours(1),
            NowUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            MinimumNotice = TimeSpan.Zero,
            Resources =
            [
                new ResourceAvailability
                {
                    ResourceId = Stylist,
                    Windows = [new WeeklyWindow(DayOfWeek.Sunday, new TimeOnly(0, 0), new TimeOnly(6, 0))],
                    Busy = [],
                },
            ],
        });

        // 00:00 CET through 06:00 CEST is five elapsed hours, so five hourly slots.
        Assert.Equal(5, result.Count);
    }

    private static IReadOnlyList<AvailabilitySlot> Calculate(DateOnly date) =>
        SlotCalculator.Calculate(new AvailabilityRequest
        {
            FromDate = date,
            ToDate = date,
            TimeZone = Amsterdam,
            ServiceDuration = TimeSpan.FromMinutes(30),
            SlotInterval = TimeSpan.FromMinutes(30),
            NowUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            MinimumNotice = TimeSpan.Zero,
            Resources =
            [
                new ResourceAvailability
                {
                    ResourceId = Stylist,
                    Windows = [new WeeklyWindow(DayOfWeek.Sunday, new TimeOnly(9, 0), new TimeOnly(17, 0))],
                    Busy = [],
                },
            ],
        });
}
