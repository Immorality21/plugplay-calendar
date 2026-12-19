namespace PlugPlay.Domain.Scheduling;

/// <summary>Conversions between a tenant's wall-clock time and instants.</summary>
/// <remarks>
/// Every booking app that stores local times eventually breaks on the two days a year
/// when wall-clock time is not a function of the instant. These helpers make the two
/// awkward cases explicit rather than letting them throw in production.
/// </remarks>
public static class TimeZoneExtensions
{
    /// <summary>Resolves a local date and wall-clock time to a single instant.</summary>
    /// <remarks>
    /// Returned normalised to UTC, not carrying the zone's offset. The value is an instant,
    /// so the offset is noise, and Npgsql rejects a DateTimeOffset parameter whose offset
    /// is anything but zero when the column is timestamptz. Normalising here keeps that
    /// from having to be remembered at every call site that touches the database.
    /// </remarks>
    public static DateTimeOffset ToInstant(this TimeZoneInfo zone, DateOnly date, TimeOnly time)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);

        // Spring forward: this wall-clock time does not exist. Roll to the first time that
        // does, so "we open at 02:00" still opens on transition day instead of throwing.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        // Autumn fall-back: the wall clock passes this time twice. Take the first pass,
        // which is the larger UTC offset and matches how a person reads a rota.
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>The tenant-local calendar date an instant falls on.</summary>
    public static DateOnly ToLocalDate(this TimeZoneInfo zone, DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
    }
}
