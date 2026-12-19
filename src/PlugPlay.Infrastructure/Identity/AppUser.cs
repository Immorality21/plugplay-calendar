using Microsoft.AspNetCore.Identity;

namespace PlugPlay.Infrastructure.Identity;

/// <summary>A person who signs in to the dashboard. Users are not tenant-scoped: one
/// account can administer several businesses, so the link lives on
/// <see cref="Domain.Tenancy.TenantMember"/> rather than here.</summary>
public class AppUser : IdentityUser<Guid>
{
    public string? DisplayName { get; set; }

    /// <summary>Tenant selected on last sign-in, so a user with one business lands
    /// straight on their dashboard instead of a chooser.</summary>
    public Guid? LastActiveTenantId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class AppRole : IdentityRole<Guid>
{
}
