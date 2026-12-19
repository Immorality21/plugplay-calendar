using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Tenancy;

/// <summary>A publishable key pasted into a customer's own website.</summary>
/// <remarks>
/// This key is public by design: it ships in the page source of every site running the
/// widget, so anyone can read it. It is therefore not a secret and grants only what an
/// anonymous visitor needs, which is reading availability and creating a booking. It can
/// neither read the diary nor change the business's settings.
/// <para>
/// What stops a key lifted from someone's homepage being used elsewhere is
/// <see cref="AllowedOrigins"/>. The API checks the browser's Origin header against it, so
/// a stolen key only works from the sites its owner has registered.
/// </para>
/// </remarks>
public class WidgetKey : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    public Tenant? Tenant { get; set; }

    /// <summary>Format <c>pk_test_{24 chars}</c> or <c>pk_live_{24 chars}</c>. The prefix
    /// is there so a key found in a log or a support ticket is instantly recognisable,
    /// and so test traffic can be told apart from real bookings.</summary>
    public required string Key { get; set; }

    /// <summary>Origins allowed to use this key, compared exactly, for example
    /// "https://salon-maria.nl". An empty list means the key has not been installed
    /// anywhere yet and every browser request carrying it is refused.</summary>
    public List<string> AllowedOrigins { get; set; } = [];

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Updated at most once an hour, so the dashboard can show "last used" without
    /// turning every availability lookup into a write.</summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    public bool IsActive => RevokedAt is null;

    /// <summary>Exact-match origin check. Origin is set by the browser and cannot be
    /// forged by page script, which is what makes it worth checking at all. A request with
    /// no Origin header is not from a browser, so it is not covered by this and is handled
    /// by the caller.</summary>
    public bool AllowsOrigin(string origin) =>
        AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase);
}
