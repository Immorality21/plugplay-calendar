using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Api.Features.Tenancy;

/// <summary>Resolves which business a public request belongs to, from its widget key.</summary>
/// <remarks>
/// Runs on every endpoint under the public group. Until it succeeds there is no tenant in
/// scope, and because the query filters fail closed, any handler reached without it would
/// read an empty database rather than the wrong business's data.
/// </remarks>
public sealed class WidgetKeyFilter : IEndpointFilter
{
    public const string HeaderName = "X-PlugPlay-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var presented = http.Request.Headers[HeaderName].ToString();

        if (!PublishableKey.HasValidShape(presented))
        {
            return Results.Problem(
                title: "Missing or malformed widget key",
                detail: $"Send your publishable key in the {HeaderName} header.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var db = http.RequestServices.GetRequiredService<AppDbContext>();

        // IgnoreQueryFilters is required and is the one place it is: the tenant filter
        // cannot help find the row that establishes the tenant.
        var key = await db.Set<WidgetKey>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Key == presented, http.RequestAborted);

        if (key is null || !key.IsActive)
        {
            // Deliberately the same response as a malformed key: telling a caller that a
            // key exists but is revoked is information they have no use for.
            return Results.Problem(
                title: "Unknown widget key",
                detail: "This key is not recognised, or has been revoked.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        // Origin is set by the browser and page script cannot forge it, so for requests
        // that come from a browser this pins the key to the sites its owner registered.
        //
        // It is not a general defence against misuse and is not meant to be: anyone holding
        // the key can call this API from a script with no Origin header at all. What the
        // check buys is that a key lifted from one salon's homepage cannot simply be
        // embedded on another site. Rate limiting and the key's low privilege, not this,
        // are what bound the rest.
        var origin = http.Request.Headers.Origin.ToString();

        if (!string.IsNullOrEmpty(origin) && !key.AllowsOrigin(origin))
        {
            return Results.Problem(
                title: "Origin not allowed for this key",
                detail: $"'{origin}' is not registered against this key.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        http.RequestServices.GetRequiredService<TenantContext>().SetTenant(key.TenantId);

        return await next(context);
    }
}
