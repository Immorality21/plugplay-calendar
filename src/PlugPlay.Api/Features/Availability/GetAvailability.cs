namespace PlugPlay.Api.Features.Availability;

/// <summary>GET /v1/public/availability — the slots the widget offers.</summary>
public static class GetAvailability
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.MapGet("/availability", HandleAsync)
            .WithName("GetAvailability")
            .WithSummary("Bookable start times for a service over a date range.");
    }

    private static async Task<IResult> HandleAsync(
        Guid serviceId,
        DateOnly from,
        DateOnly to,
        Guid? resourceId,
        AvailabilityQuery query,
        CancellationToken ct)
    {
        if (to < from)
        {
            return Results.Problem(
                title: "Invalid date range",
                detail: "'to' must not be before 'from'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (to.DayNumber - from.DayNumber >= AvailabilityQuery.MaxRangeDays)
        {
            return Results.Problem(
                title: "Date range too long",
                detail: $"Ask for at most {AvailabilityQuery.MaxRangeDays} days at a time.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await query.RunAsync(serviceId, from, to, resourceId, ct);

        if (!result.Found)
        {
            return Results.Problem(
                title: "Service not found",
                detail: "No active service with that id.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var zone = result.Zone!;

        return Results.Ok(new AvailabilityResponse(
            result.Tenant!.TimeZoneId,
            new ServiceSummary(
                result.Service!.Id,
                result.Service.Name,
                (int)result.Service.Duration.TotalMinutes,
                result.Service.PriceMinorUnits,
                result.Service.Currency),
            [.. result.Slots.Select(slot => new SlotResponse(
                // Returned in the tenant's own offset rather than as a Z instant, so the
                // widget can render "09:00" without having to convert, and so a human
                // reading the response sees the local time the salon means.
                TimeZoneInfo.ConvertTime(slot.StartUtc, zone),
                TimeZoneInfo.ConvertTime(slot.EndUtc, zone),
                [.. slot.ResourceIds.Select(id =>
                    new ResourceSummary(id, result.ResourceNames.GetValueOrDefault(id, "")))]))]));
    }
}

public sealed record AvailabilityResponse(
    string TimeZone,
    ServiceSummary Service,
    IReadOnlyList<SlotResponse> Slots);

public sealed record ServiceSummary(
    Guid Id,
    string Name,
    int DurationMinutes,
    int? PriceMinorUnits,
    string Currency);

public sealed record SlotResponse(
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<ResourceSummary> Resources);

public sealed record ResourceSummary(Guid Id, string Name);
