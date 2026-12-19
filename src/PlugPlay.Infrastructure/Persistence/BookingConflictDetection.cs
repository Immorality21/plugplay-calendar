using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace PlugPlay.Infrastructure.Persistence;

/// <summary>Recognises the overlap constraint firing.</summary>
/// <remarks>
/// Lives here rather than in the API so that Npgsql stays an infrastructure concern and
/// handlers do not have to know which provider is underneath, or memorise SQLSTATEs.
/// </remarks>
public static class BookingConflictDetection
{
    /// <summary>SQLSTATE 23P01, exclusion_violation. Raised when a booking overlaps one
    /// already held for the same member of staff.</summary>
    private const string ExclusionViolation = "23P01";

    /// <summary>True when this save failed because the slot was taken between the
    /// availability check and the insert. The caller turns that into a 409 rather than a
    /// 500: nothing is broken, the customer was simply beaten to it.</summary>
    public static bool IsSlotTakenConflict(this DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.InnerException is PostgresException { SqlState: ExclusionViolation };
    }
}
