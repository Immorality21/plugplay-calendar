using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Bookings;
using PlugPlay.Api.Features.Catalog;
using PlugPlay.Api.Features.Tenancy;

namespace PlugPlay.Api.Features;

/// <summary>The two surfaces a customer's browser reaches, neither of which involves an
/// account.</summary>
/// <remarks>
/// They are separate route prefixes because they accept different credentials, and the
/// prefix is the only part a reader sees before the request is made. An earlier version
/// put both under <c>/v1/public</c> and told them apart by group alone, which meant
/// <c>POST /v1/public/bookings</c> needed a key while
/// <c>DELETE /v1/public/bookings/{token}</c> did not, with nothing in the URL to say so.
/// Prefix, group and credential now line up.
/// </remarks>
public static class PublicApi
{
    /// <summary>Called by the widget running on a customer's own website.</summary>
    public const string WidgetPrefix = "/v1/public";

    /// <summary>Reached from the link in the customer's confirmation email. Phase 5 builds
    /// that link, so the prefix is a constant rather than a string in two places.</summary>
    public const string ManagePrefix = "/v1/manage";

    /// <summary>Services, availability and booking, authenticated by publishable key.</summary>
    /// <remarks>
    /// The filter establishes the tenant before any handler runs. Because the query
    /// filters fail closed, an endpoint reached without it reads an empty database rather
    /// than the wrong business's diary.
    /// </remarks>
    public static IEndpointRouteBuilder MapWidgetApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var widget = app.MapGroup(WidgetPrefix)
            .AddEndpointFilter<WidgetKeyFilter>()
            .RequireRateLimiting(ApiPolicies.PublicRateLimit)
            .WithTags("Widget");

        GetServices.Map(widget);
        GetAvailability.Map(widget);
        CreateBooking.Map(widget);

        return app;
    }

    /// <summary>A customer's view of their own booking, authenticated by the manage token
    /// in the path.</summary>
    /// <remarks>
    /// No widget key here on purpose: someone clicking a link in their inbox is not on a
    /// page running the widget. The token is the credential, so these handlers read with
    /// <c>IgnoreQueryFilters</c>; see <see cref="ManageBooking"/>.
    /// </remarks>
    public static IEndpointRouteBuilder MapManageApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var manage = app.MapGroup(ManagePrefix)
            .RequireRateLimiting(ApiPolicies.PublicRateLimit)
            .WithTags("Manage booking");

        ManageBooking.Map(manage);

        return app;
    }
}
