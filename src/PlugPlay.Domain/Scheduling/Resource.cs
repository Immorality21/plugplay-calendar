using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>A member of staff who takes bookings.</summary>
public class Resource : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    /// <summary>Set when this person also signs in to the dashboard.</summary>
    public Guid? UserId { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<OpeningHours> OpeningHours { get; set; } = [];
}
