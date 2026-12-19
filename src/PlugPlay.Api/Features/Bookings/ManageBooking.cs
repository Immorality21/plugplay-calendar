using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;
using PlugPlay.Infrastructure.Persistence;

namespace PlugPlay.Api.Features.Bookings;

/// <summary>The customer's own view of a booking, reached by the link they were emailed.</summary>
/// <remarks>
/// These endpoints take no widget key. The manage token is itself the credential, and
/// requiring a key as well would mean the cancel link only worked from a page running the
/// widget, which is not where someone clicking a link in their inbox ends up.
/// <para>
/// Because there is no key, there is no tenant established either, so both handlers read
/// with <c>IgnoreQueryFilters</c>. The token is globally unique, so matching on it alone
/// identifies exactly one booking.
/// </para>
/// </remarks>
public static class ManageBooking
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/bookings/{manageToken}", GetAsync)
            .WithName("GetBookingByToken")
            .WithSummary("Look up a booking from its manage link.");

        app.MapDelete("/bookings/{manageToken}", CancelAsync)
            .WithName("CancelBookingByToken")
            .WithSummary("Cancel a booking from its manage link.");
    }

    private static async Task<IResult> GetAsync(string manageToken, AppDbContext db, CancellationToken ct)
    {
        var booking = await LoadAsync(db, manageToken, tracked: false, ct);

        if (booking is null)
        {
            return NotFound();
        }

        var zone = await ResolveZoneAsync(db, booking.TenantId, ct);

        return Results.Ok(ToResponse(booking, zone));
    }

    private static async Task<IResult> CancelAsync(string manageToken, AppDbContext db, CancellationToken ct)
    {
        var booking = await LoadAsync(db, manageToken, tracked: true, ct);

        if (booking is null)
        {
            return NotFound();
        }

        var zone = await ResolveZoneAsync(db, booking.TenantId, ct);

        // Cancelling an already-cancelled booking is not an error. The customer clicked the
        // link twice, or the business cancelled it first; either way the outcome they asked
        // for is already true.
        if (booking.Status is BookingStatus.Cancelled)
        {
            return Results.Ok(ToResponse(booking, zone));
        }

        if (booking.Status is BookingStatus.Completed or BookingStatus.NoShow)
        {
            return Results.Problem(
                title: "Booking can no longer be cancelled",
                detail: "This appointment has already taken place.",
                statusCode: StatusCodes.Status409Conflict);
        }

        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = DateTimeOffset.UtcNow;
        booking.CancellationReason = "Cancelled by the customer";

        // The row stays, with its status changed. The exclusion constraint skips cancelled
        // bookings, so the slot is free again immediately, while the history of who
        // cancelled what is kept.
        await db.SaveChangesAsync(ct);

        return Results.Ok(ToResponse(booking, zone));
    }

    private static Task<Booking?> LoadAsync(
        AppDbContext db,
        string manageToken,
        bool tracked,
        CancellationToken ct)
    {
        var query = db.Set<Booking>()
            .IgnoreQueryFilters()
            .Include(b => b.Service)
            .Include(b => b.Resource)
            .Where(b => b.ManageToken == manageToken);

        return (tracked ? query : query.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    private static async Task<TimeZoneInfo> ResolveZoneAsync(AppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var id = await db.Set<Tenant>()
            .IgnoreQueryFilters()
            .Where(t => t.Id == tenantId)
            .Select(t => t.TimeZoneId)
            .FirstOrDefaultAsync(ct);

        try
        {
            return id is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>A wrong token and a deleted booking are the same response on purpose: a
    /// caller trying tokens learns nothing from the difference.</summary>
    private static IResult NotFound() =>
        Results.Problem(
            title: "Booking not found",
            detail: "This link is not valid.",
            statusCode: StatusCodes.Status404NotFound);

    private static ManageBookingResponse ToResponse(Booking booking, TimeZoneInfo zone) =>
        new(
            TimeZoneInfo.ConvertTime(booking.StartUtc, zone),
            TimeZoneInfo.ConvertTime(booking.EndUtc, zone),
            booking.Status.ToString(),
            booking.Service?.Name ?? "",
            booking.Resource?.Name ?? "",
            booking.CustomerName);
}

public sealed record ManageBookingResponse(
    DateTimeOffset Start,
    DateTimeOffset End,
    string Status,
    string ServiceName,
    string ResourceName,
    string CustomerName);
