using PlugPlay.Domain.Common;
using PlugPlay.Domain.Scheduling;

namespace PlugPlay.Domain.Tests.Scheduling;

public class SlotCalculatorTests
{
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private static readonly Guid StylistA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StylistB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>Monday 2026-01-05, a plain winter-time weekday (UTC+1).</summary>
    private static readonly DateOnly Monday = new(2026, 1, 5);

    private static AvailabilityRequest Request(
        IReadOnlyList<ResourceAvailability> resources,
        DateOnly? from = null,
        DateOnly? to = null,
        TimeSpan? duration = null,
        TimeSpan? interval = null,
        TimeSpan? bufferBefore = null,
        TimeSpan? bufferAfter = null,
        DateTimeOffset? now = null,
        TimeSpan? minimumNotice = null) => new()
        {
            FromDate = from ?? Monday,
            ToDate = to ?? from ?? Monday,
            TimeZone = Amsterdam,
            ServiceDuration = duration ?? TimeSpan.FromMinutes(30),
            SlotInterval = interval ?? TimeSpan.FromMinutes(30),
            BufferBefore = bufferBefore ?? TimeSpan.Zero,
            BufferAfter = bufferAfter ?? TimeSpan.Zero,
            // Far enough in the past that the lead-time rule never interferes unless a
            // test is specifically about it.
            NowUtc = now ?? new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero),
            MinimumNotice = minimumNotice ?? TimeSpan.Zero,
            Resources = resources,
        };

    private static ResourceAvailability Stylist(
        Guid id,
        TimeOnly open,
        TimeOnly close,
        DayOfWeek day = DayOfWeek.Monday,
        IReadOnlyList<Period>? busy = null) => new()
        {
            ResourceId = id,
            Windows = [new WeeklyWindow(day, open, close)],
            Busy = busy ?? [],
        };

    private static Period Local(DateOnly date, TimeOnly start, TimeSpan length)
    {
        var from = Amsterdam.ToInstant(date, start);
        return new Period(from, from + length);
    }

    [Fact]
    public void Generates_one_slot_per_interval_within_opening_hours()
    {
        var result = SlotCalculator.Calculate(
            Request([Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(12, 0))]));

        // 09:00 to 12:00 at 30-minute spacing, last slot must still end by 12:00.
        Assert.Equal(6, result.Count);
        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(9, 0)), result[0].StartUtc);
        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(11, 30)), result[^1].StartUtc);
    }

    [Fact]
    public void Does_not_offer_a_slot_that_would_overrun_closing_time()
    {
        // A 45-minute service in a 09:00-10:00 window can start at 09:00 or 09:15; a
        // 09:30 start would run to 10:15 and must not be offered.
        var result = SlotCalculator.Calculate(Request(
            [Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(10, 0))],
            duration: TimeSpan.FromMinutes(45),
            interval: TimeSpan.FromMinutes(15)));

        Assert.Equal(2, result.Count);
        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(9, 0)), result[0].StartUtc);
        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(9, 15)), result[^1].StartUtc);
    }

    [Fact]
    public void Excludes_slots_taken_by_an_existing_booking()
    {
        var booked = Local(Monday, new TimeOnly(10, 0), TimeSpan.FromMinutes(30));

        var result = SlotCalculator.Calculate(
            Request([Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(12, 0), busy: [booked])]));

        Assert.DoesNotContain(result, slot => slot.StartUtc == booked.Start);
        Assert.Equal(5, result.Count);
    }

    [Fact]
    public void Treats_back_to_back_appointments_as_non_overlapping()
    {
        // 09:00-09:30 is busy; 09:30 must still be offered. A closed interval would
        // wrongly swallow it, which is why Period is half-open.
        var booked = Local(Monday, new TimeOnly(9, 0), TimeSpan.FromMinutes(30));

        var result = SlotCalculator.Calculate(
            Request([Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(11, 0), busy: [booked])]));

        Assert.Contains(result, slot => slot.StartUtc == Amsterdam.ToInstant(Monday, new TimeOnly(9, 30)));
    }

    [Fact]
    public void Buffers_block_the_slots_surrounding_an_existing_booking()
    {
        // With 15 minutes either side, a 10:00-10:30 booking also rules out 09:30 (whose
        // trailing buffer would run to 10:15) and 10:30 (whose leading buffer starts 10:15).
        var booked = Local(Monday, new TimeOnly(10, 0), TimeSpan.FromMinutes(30));

        var result = SlotCalculator.Calculate(Request(
            [Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(12, 0), busy: [booked])],
            bufferBefore: TimeSpan.FromMinutes(15),
            bufferAfter: TimeSpan.FromMinutes(15)));

        var starts = result.Select(s => s.StartUtc).ToList();
        Assert.DoesNotContain(Amsterdam.ToInstant(Monday, new TimeOnly(9, 30)), starts);
        Assert.DoesNotContain(Amsterdam.ToInstant(Monday, new TimeOnly(10, 0)), starts);
        Assert.DoesNotContain(Amsterdam.ToInstant(Monday, new TimeOnly(10, 30)), starts);
        Assert.Contains(Amsterdam.ToInstant(Monday, new TimeOnly(9, 0)), starts);
        Assert.Contains(Amsterdam.ToInstant(Monday, new TimeOnly(11, 0)), starts);
    }

    [Fact]
    public void Merges_the_same_start_time_offered_by_several_resources()
    {
        var result = SlotCalculator.Calculate(Request(
        [
            Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(10, 0)),
            Stylist(StylistB, new TimeOnly(9, 0), new TimeOnly(10, 0)),
        ]));

        Assert.Equal(2, result.Count);
        Assert.All(result, slot => Assert.Equal(2, slot.ResourceIds.Count));
    }

    [Fact]
    public void Keeps_a_slot_offered_by_the_free_resource_only()
    {
        var result = SlotCalculator.Calculate(Request(
        [
            Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(10, 0),
                busy: [Local(Monday, new TimeOnly(9, 0), TimeSpan.FromMinutes(30))]),
            Stylist(StylistB, new TimeOnly(9, 0), new TimeOnly(10, 0)),
        ]));

        var nine = result.Single(s => s.StartUtc == Amsterdam.ToInstant(Monday, new TimeOnly(9, 0)));
        Assert.Equal([StylistB], nine.ResourceIds);
    }

    [Fact]
    public void Suppresses_slots_inside_the_minimum_notice_period()
    {
        var now = Amsterdam.ToInstant(Monday, new TimeOnly(9, 0));

        var result = SlotCalculator.Calculate(Request(
            [Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(12, 0))],
            now: now,
            minimumNotice: TimeSpan.FromHours(2)));

        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(11, 0)), result[0].StartUtc);
    }

    [Fact]
    public void Returns_nothing_when_the_resource_is_closed_that_day()
    {
        var result = SlotCalculator.Calculate(
            Request([Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(17, 0), day: DayOfWeek.Sunday)]));

        Assert.Empty(result);
    }

    [Fact]
    public void Returns_nothing_when_the_range_is_inverted()
    {
        var result = SlotCalculator.Calculate(Request(
            [Stylist(StylistA, new TimeOnly(9, 0), new TimeOnly(17, 0))],
            from: Monday,
            to: Monday.AddDays(-1)));

        Assert.Empty(result);
    }

    [Fact]
    public void Supports_a_window_that_crosses_midnight()
    {
        // 22:00-02:00 is four hours of bookable time opening on the Monday, so hourly
        // slots run 22:00, 23:00, 00:00 and 01:00 with the last ending exactly at close.
        var result = SlotCalculator.Calculate(Request(
            [Stylist(StylistA, new TimeOnly(22, 0), new TimeOnly(2, 0))],
            duration: TimeSpan.FromHours(1),
            interval: TimeSpan.FromHours(1)));

        Assert.Equal(4, result.Count);
        Assert.Equal(Amsterdam.ToInstant(Monday, new TimeOnly(22, 0)), result[0].StartUtc);
        Assert.Equal(
            Amsterdam.ToInstant(Monday.AddDays(1), new TimeOnly(1, 0)),
            result[^1].StartUtc);
    }
}
