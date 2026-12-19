using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>One recurring weekly window of bookable time, in the tenant's local time.
/// A split day (09:00-12:30 and 13:30-18:00, closed for lunch) is two rows, which is
/// why this is a collection rather than an open/close pair on the resource.</summary>
public class OpeningHours : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    /// <summary>Null means the window applies to every resource in the tenant
    /// (shop-wide hours); set it to override for one stylist's part-time schedule.</summary>
    public Guid? ResourceId { get; set; }

    public Resource? Resource { get; set; }

    public DayOfWeek DayOfWeek { get; set; }

    /// <summary>Local wall-clock start, interpreted in <see cref="Tenancy.Tenant.TimeZoneId"/>.</summary>
    public TimeOnly StartTime { get; set; }

    public TimeOnly EndTime { get; set; }
}
