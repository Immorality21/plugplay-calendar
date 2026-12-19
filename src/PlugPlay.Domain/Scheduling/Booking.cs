using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Common;

namespace PlugPlay.Domain.Scheduling;

/// <summary>A confirmed or pending appointment.</summary>
/// <remarks>
/// <see cref="StartUtc"/>/<see cref="EndUtc"/> cover the appointment the customer sees.
/// <see cref="BlockedStartUtc"/>/<see cref="BlockedEndUtc"/> additionally cover the
/// service buffers and are what the database exclusion constraint guards, so two
/// appointments cannot be booked so close together that their prep time collides.
/// The buffers are denormalised onto the booking because changing a service's buffer
/// later must not silently invalidate appointments already in the diary.
/// </remarks>
public class Booking : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }

    public Guid ResourceId { get; set; }

    public Resource? Resource { get; set; }

    public Guid ServiceId { get; set; }

    public Service? Service { get; set; }

    public DateTimeOffset StartUtc { get; set; }

    public DateTimeOffset EndUtc { get; set; }

    public DateTimeOffset BlockedStartUtc { get; set; }

    public DateTimeOffset BlockedEndUtc { get; set; }

    public BookingStatus Status { get; set; } = BookingStatus.Pending;

    public required string CustomerName { get; set; }

    public required string CustomerEmail { get; set; }

    public string? CustomerPhone { get; set; }

    public string? Notes { get; set; }

    /// <summary>Unguessable token in the "manage your booking" link emailed to the
    /// customer. It is how someone with no account cancels or reschedules.</summary>
    public required string ManageToken { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public string? CancellationReason { get; set; }

    public Period ToPeriod() => new(StartUtc, EndUtc);

    public Period ToBlockedPeriod() => new(BlockedStartUtc, BlockedEndUtc);

    /// <summary>Statuses that still occupy the resource. Cancelled and no-show bookings
    /// release their slot; the database constraint uses the same predicate.</summary>
    public static readonly BookingStatus[] BlockingStatuses =
    [
        BookingStatus.Pending,
        BookingStatus.Confirmed,
        BookingStatus.Completed,
    ];
}

public enum BookingStatus
{
    /// <summary>Awaiting email confirmation, or awaiting the business to accept it.</summary>
    Pending = 0,
    Confirmed = 1,
    Cancelled = 2,
    NoShow = 3,
    Completed = 4,
}
