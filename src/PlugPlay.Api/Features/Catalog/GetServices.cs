using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Catalog;
using PlugPlay.Infrastructure.Persistence;

namespace PlugPlay.Api.Features.Catalog;

/// <summary>GET /v1/public/services — what the widget opens with.</summary>
/// <remarks>
/// The first call the widget makes. Availability takes a service id, so without this the
/// widget would have nothing to show on its first screen.
/// </remarks>
public static class GetServices
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.MapGet("/services", HandleAsync)
            .WithName("GetServices")
            .WithSummary("Services a customer can book.");
    }

    private static async Task<IResult> HandleAsync(AppDbContext db, CancellationToken ct)
    {
        // No tenant filter needed in the query itself: the widget key filter established
        // the tenant, and the global filter applies it. Inactive services are withheld
        // because this response is public, and a service a business has switched off is
        // not something its customers should still see.
        var services = await db.Set<Service>().AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .Select(s => new ServiceListItem(
                s.Id,
                s.Name,
                s.Description,
                (int)s.Duration.TotalMinutes,
                s.Color))
            .ToListAsync(ct);

        return Results.Ok(new ServiceListResponse(services));
    }
}

public sealed record ServiceListResponse(IReadOnlyList<ServiceListItem> Services);

/// <summary>Richer than the summary the availability response echoes back, because this is
/// what the widget renders a choice from: it needs the description and the colour, not
/// just the name of the service it already asked about.</summary>
/// <remarks>
/// Buffers are deliberately absent. They are the business's own setup and teardown time
/// and are already accounted for in the slots offered, so showing a customer that their
/// 30-minute haircut occupies 45 minutes of a stylist's day would only confuse them.
/// </remarks>
public sealed record ServiceListItem(
    Guid Id,
    string Name,
    string? Description,
    int DurationMinutes,
    string Color);
