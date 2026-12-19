using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>A one-off closure that overrides opening hours: a public holiday, a week of
/// annual leave, a dentist appointment the stylist blocked out.</summary>
public class TimeOff : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    /// <summary>Null closes the whole business (Christmas Day).</summary>
    public Guid? ResourceId { get; set; }

    public Resource? Resource { get; set; }

    public DateTimeOffset StartUtc { get; set; }

    public DateTimeOffset EndUtc { get; set; }

    public string? Reason { get; set; }

    public Period ToPeriod() => new(StartUtc, EndUtc);
}
