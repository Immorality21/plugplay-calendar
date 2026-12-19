using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Tenancy;

/// <summary>Links an identity user to a tenant. A user may belong to several tenants
/// (a chain owner, or an accountant managing multiple salons), so the active tenant is
/// resolved per request rather than baked into the user record.</summary>
public class TenantMember : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    public Tenant? Tenant { get; set; }

    /// <summary>Foreign key to the Identity user. Deliberately a bare Guid: the domain
    /// project must not take a dependency on ASP.NET Core Identity.</summary>
    public Guid UserId { get; set; }

    public TenantRole Role { get; set; } = TenantRole.Staff;
}

public enum TenantRole
{
    /// <summary>Sees and manages their own calendar only.</summary>
    Staff = 0,

    /// <summary>Manages services, opening hours and every calendar.</summary>
    Manager = 1,

    /// <summary>Everything, plus billing and deleting the account.</summary>
    Owner = 2,
}
