using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Tenancy;

/// <summary>A customer company: the hairdresser, the dentist, the garage.</summary>
public class Tenant : Entity
{
    public required string Name { get; set; }

    /// <summary>URL-safe identifier for the hosted booking page at /book/{slug}.</summary>
    public required string Slug { get; set; }

    /// <summary>IANA zone, for example "Europe/Amsterdam". Opening hours are read in this
    /// zone; stored timestamps are UTC. A fixed offset would not survive a daylight-saving
    /// change, because it cannot express "09:00 local" on both sides of one.</summary>
    public required string TimeZoneId { get; set; }

    public string? ContactEmail { get; set; }

    public bool IsSuspended { get; set; }

    public ICollection<TenantMember> Members { get; set; } = [];
}
