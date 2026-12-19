using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Catalog;

/// <summary>Something a customer can book: "Cut and blow-dry", "MOT test", "Consultation".</summary>
public class Service : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>How long the customer occupies the resource.</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Setup time that must be free before the appointment (greeting, prep).
    /// It is reserved on the calendar but is not offered as bookable time.</summary>
    public TimeSpan BufferBefore { get; set; } = TimeSpan.Zero;

    /// <summary>Teardown time after the appointment (cleaning, notes, chair turnaround).</summary>
    public TimeSpan BufferAfter { get; set; } = TimeSpan.Zero;

    /// <summary>Minor units of <see cref="Currency"/> (cents), or null to hide pricing.
    /// Integer minor units, never decimal: money in floating point is a defect waiting to ship.</summary>
    public int? PriceMinorUnits { get; set; }

    public string Currency { get; set; } = "EUR";

    /// <summary>Hex colour used in the dashboard calendar and the widget.</summary>
    public string Color { get; set; } = "#4f46e5";

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}
