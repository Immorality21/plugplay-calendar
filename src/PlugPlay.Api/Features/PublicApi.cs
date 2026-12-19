using PlugPlay.Api.Features.Availability;
using PlugPlay.Api.Features.Bookings;
using PlugPlay.Api.Features.Tenancy;

namespace PlugPlay.Api.Features;

/// <summary>Composition root for the public surface.</summary>
/// <remarks>
/// The groups live here rather than in <c>Program</c> so that the host file stays a list
/// of areas, and so that what a group applies to every endpoint inside it -- the key
/// filter, the rate limit -- is visible next to the endpoints it covers rather than in the
/// middle of service registration.
/// </remarks>
public static class PublicApi
{
    public static IEndpointRouteBuilder MapPublicApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Called by the widget on a customer's site, with a publishable key. The filter
        // establishes the tenant before any handler runs; because the query filters fail
        // closed, an endpoint reached without it reads an empty database rather than the
        // wrong business's diary.
        var widget = app.MapGroup("/v1/public")
            .AddEndpointFilter<WidgetKeyFilter>()
            .RequireRateLimiting(ApiPolicies.PublicRateLimit)
            .WithTags("Widget");

        GetAvailability.Map(widget);
        CreateBooking.Map(widget);

        // Reached from the link in the customer's email, where there is no widget and no
        // key. The manage token is the credential; see ManageBooking.
        var manage = app.MapGroup("/v1/public")
            .RequireRateLimiting(ApiPolicies.PublicRateLimit)
            .WithTags("Manage booking");

        ManageBooking.Map(manage);

        return app;
    }
}
