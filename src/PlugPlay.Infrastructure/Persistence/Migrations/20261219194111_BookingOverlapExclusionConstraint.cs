using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlugPlay.Infrastructure.Persistence.Migrations;

/// <summary>
/// Stops a member of staff being double-booked.
/// </summary>
/// <remarks>
/// Two customers can be looking at the same free 14:00 slot and both press book at the
/// same moment. Checking availability first does not help. Between the SELECT and the
/// INSERT there is a gap, and under READ COMMITTED neither transaction can see the
/// other's uncommitted row. A serializable transaction or an application lock would work,
/// but both slow down bookings that were never going to conflict, and both depend on
/// every future code path remembering to take them.
/// <para>
/// A GiST exclusion constraint puts the rule in the table instead. Postgres refuses the
/// second insert, the API turns error 23P01 into "that slot has just gone", and the rule
/// still holds for a dashboard edit, a calendar sync, or an UPDATE run by hand during an
/// incident.
/// </para>
/// Written as SQL because EF Core cannot model exclusion constraints. It sits in its own
/// migration so the generated schema migration stays safe to delete and regenerate.
/// </remarks>
public partial class _20261219194111_BookingOverlapExclusionConstraint : Migration
{
    /// <summary>Statuses that still hold the slot: Pending, Confirmed, Completed. Must
    /// match <c>Booking.BlockingStatuses</c>. Cancelled and no-show bookings release their
    /// slot, so they are excluded and cannot block a rebooking.</summary>
    private const string BlockingStatuses = "0, 1, 4";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        // GiST needs btree_gist to index equality on a uuid. It ships with Postgres and is
        // allowed on Neon, Supabase, Azure Flexible Server and RDS.
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

        // '[)' makes the range half-open, matching Period in the domain, so a booking
        // ending at 10:30 does not clash with one starting at 10:30.
        //
        // The range covers the blocked window rather than the appointment, so a service's
        // prep and teardown buffers are protected too.
        //
        // The table name is pinned in BookingConfiguration.ToTable, so this SQL does not
        // depend on EF's naming conventions staying put.
        migrationBuilder.Sql($"""
            ALTER TABLE "Bookings"
                ADD CONSTRAINT "ex_Bookings_no_overlap_per_resource"
                EXCLUDE USING gist (
                    "ResourceId" WITH =,
                    tstzrange("BlockedStartUtc", "BlockedEndUtc", '[)') WITH &&
                )
                WHERE ("Status" = ANY (ARRAY[{BlockingStatuses}]));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("""
            ALTER TABLE "Bookings"
                DROP CONSTRAINT IF EXISTS "ex_Bookings_no_overlap_per_resource";
            """);

        // btree_gist stays installed. Dropping an extension could break anything else in
        // the database that has come to rely on it.
    }
}
