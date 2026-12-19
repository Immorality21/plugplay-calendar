using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Common;
using PlugPlay.Api.Features;
using PlugPlay.Api.Features.Availability;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;

namespace PlugPlay.Api.Features.Bookings;

/// <summary>POST /v1/public/bookings — take a booking from the widget.</summary>
public static class CreateBooking
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.MapPost("/bookings", HandleAsync)
            .WithName("CreateBooking")
            .WithSummary("Reserve a slot.");
    }

    private static async Task<IResult> HandleAsync(
        CreateBookingRequest request,
        AppDbContext db,
        AvailabilityQuery availability,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Name and email are checked by the validation filter from their annotations.
        // Start is a value type, so an omitted one arrives as default rather than null and
        // no attribute catches it; without this it would fall through to the slot lookup
        // and be reported as a 409, which tells the caller the wrong thing about a request
        // that was simply incomplete.
        if (request.Start == default)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Start)] = ["A start time is required."],
            });
        }

        var tenant = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(ct);

        if (tenant is null)
        {
            return Results.Problem(
                title: "Tenant not found",
                statusCode: StatusCodes.Status404NotFound);
        }

        var zone = ResolveZone(tenant.TimeZoneId);

        // The widget sends back the offset it was given, which for Amsterdam is +01:00.
        // Normalise before this value reaches a query or a column: Npgsql only accepts a
        // zero offset for timestamptz.
        var start = request.Start.ToUniversalTime();
        var localDate = zone.ToLocalDate(start);

        // Ask the same engine the widget asked. This is a courtesy check, not the
        // guarantee: it turns the ordinary case of a stale slot list into a clear 409
        // instead of a constraint violation, and it rejects times that were never on
        // offer, such as the middle of the night.
        var result = await availability.RunAsync(request.ServiceId, localDate, localDate, request.ResourceId, ct);

        if (!result.Found)
        {
            return Results.Problem(
                title: "Service not found",
                detail: "No active service with that id.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var service = result.Service!;
        var slot = result.Slots.FirstOrDefault(s => s.StartUtc == start);

        if (slot is null)
        {
            return SlotGone("That start time is not available.");
        }

        // Honour an explicit choice of stylist; otherwise take the first with the slot
        // free. Phase 5 can make this smarter (fairest workload, fewest gaps); picking
        // the first keeps the behaviour obvious until there is a reason for more.
        var resourceId = request.ResourceId ?? slot.ResourceIds[0];

        if (!slot.ResourceIds.Contains(resourceId))
        {
            return SlotGone("That member of staff is not available at that time.");
        }

        var appointment = new Period(start, start + service.Duration);
        var blocked = appointment.Expand(service.BufferBefore, service.BufferAfter);

        var booking = new Booking
        {
            TenantId = tenant.Id,
            ResourceId = resourceId,
            ServiceId = service.Id,
            StartUtc = appointment.Start,
            EndUtc = appointment.End,
            BlockedStartUtc = blocked.Start,
            BlockedEndUtc = blocked.End,
            // Confirmed on creation because nothing sends mail yet. Phase 5 introduces the
            // confirmation email, and Pending becomes the state a booking waits in for it.
            // Either way the slot is held, since both statuses block.
            Status = BookingStatus.Confirmed,
            ConfirmedAt = DateTimeOffset.UtcNow,
            CustomerName = request.CustomerName.Trim(),
            CustomerEmail = request.CustomerEmail.Trim(),
            CustomerPhone = string.IsNullOrWhiteSpace(request.CustomerPhone) ? null : request.CustomerPhone.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            ManageToken = ManageToken.Create(),
        };

        db.Add(booking);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.IsSlotTakenConflict())
        {
            // Someone committed the same slot between the check above and this insert.
            // This is the race the exclusion constraint exists for, and reaching here
            // means it worked.
            return SlotGone("That slot has just gone.");
        }

        return Results.Created(
            $"{PublicApi.ManagePrefix}/bookings/{booking.ManageToken}",
            new CreateBookingResponse(
                booking.Id,
                booking.ManageToken,
                TimeZoneInfo.ConvertTime(booking.StartUtc, zone),
                TimeZoneInfo.ConvertTime(booking.EndUtc, zone),
                result.ResourceNames.GetValueOrDefault(resourceId, ""),
                service.Name));
    }

    private static IResult SlotGone(string detail) =>
        Results.Problem(
            title: "Slot unavailable",
            detail: detail,
            statusCode: StatusCodes.Status409Conflict);


    private static TimeZoneInfo ResolveZone(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

/// <summary><see cref="Start"/> must be one of the start times the availability endpoint
/// returned, sent back as received so there is no ambiguity about which offset was meant.</summary>
/// <remarks>
/// The lengths mirror the column widths in BookingConfiguration. Checking them here turns
/// an oversized field into a 400 naming the field, instead of a 500 from Postgres
/// rejecting the insert.
/// </remarks>
public sealed record CreateBookingRequest(
    Guid ServiceId,
    DateTimeOffset Start,
    [property: Required, StringLength(200, MinimumLength = 1)]
    string CustomerName,
    [property: Required, EmailAddress, StringLength(256)]
    string CustomerEmail,
    Guid? ResourceId = null,
    [property: StringLength(32)]
    string? CustomerPhone = null,
    [property: StringLength(2000)]
    string? Notes = null);

public sealed record CreateBookingResponse(
    Guid Id,
    string ManageToken,
    DateTimeOffset Start,
    DateTimeOffset End,
    string ResourceName,
    string ServiceName);
