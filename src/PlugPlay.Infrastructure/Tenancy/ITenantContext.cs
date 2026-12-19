namespace PlugPlay.Infrastructure.Tenancy;

/// <summary>The tenant the current request acts on behalf of.</summary>
/// <remarks>
/// Resolved per request from the widget publishable key (public API) or the signed-in
/// user's active membership (dashboard). When it is null the tenant-scoped query filters
/// match nothing, so a handler that forgets to establish a tenant returns empty results
/// rather than another company's diary.
/// </remarks>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Mutable implementation written once by the tenant-resolution middleware.</summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void SetTenant(Guid tenantId)
    {
        if (TenantId is { } existing && existing != tenantId)
        {
            throw new InvalidOperationException(
                "The tenant for this request has already been set. Re-scoping mid-request would " +
                "silently change what the already-tracked entities are filtered by.");
        }

        TenantId = tenantId;
    }
}

/// <summary>Grants access across every tenant. Only for migrations, the sign-up flow and
/// background sync jobs that iterate all tenants — never bound to an HTTP request.</summary>
public sealed class SystemTenantContext : ITenantContext
{
    public Guid? TenantId => null;
}
