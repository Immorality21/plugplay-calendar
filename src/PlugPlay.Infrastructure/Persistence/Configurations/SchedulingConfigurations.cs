using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlugPlay.Domain.Scheduling;
using PlugPlay.Domain.Tenancy;

namespace PlugPlay.Infrastructure.Persistence.Configurations;

public sealed class ResourceConfiguration : IEntityTypeConfiguration<Resource>
{
    public void Configure(EntityTypeBuilder<Resource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Resources");

        builder.Property(r => r.Name).HasMaxLength(200).IsRequired();


        // Referential integrity for the tenant column. Configured without a navigation
        // property on either side: the domain entity keeps a bare Guid, which is what kept
        // Tenant out of every aggregate, while the database still refuses a TenantId that
        // points at nothing. Cascade, because a business's data goes when the business does.
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.TenantId, r.IsActive });
        builder.HasIndex(r => r.UserId);
    }
}

public sealed class OpeningHoursConfiguration : IEntityTypeConfiguration<OpeningHours>
{
    public void Configure(EntityTypeBuilder<OpeningHours> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("OpeningHours");

        builder.HasOne(o => o.Resource)
            .WithMany(r => r.OpeningHours)
            .HasForeignKey(o => o.ResourceId)
            .OnDelete(DeleteBehavior.Cascade);

        // Loaded as a whole set per availability query, so one index on the tenant and
        // the day is enough; there are only ever a handful of rows per resource.

        // Referential integrity for the tenant column. Configured without a navigation
        // property on either side: the domain entity keeps a bare Guid, which is what kept
        // Tenant out of every aggregate, while the database still refuses a TenantId that
        // points at nothing. Cascade, because a business's data goes when the business does.
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(o => new { o.TenantId, o.DayOfWeek });
    }
}

public sealed class TimeOffConfiguration : IEntityTypeConfiguration<TimeOff>
{
    public void Configure(EntityTypeBuilder<TimeOff> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Property(t => t.Reason).HasMaxLength(500);

        builder.ToTable("TimeOff");

        builder.HasOne(t => t.Resource)
            .WithMany()
            .HasForeignKey(t => t.ResourceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t => t.HasCheckConstraint("ck_timeoff_period_ordered", "\"EndUtc\" > \"StartUtc\""));

        // Availability asks "what blocks this resource between these two instants".

        // Referential integrity for the tenant column. Configured without a navigation
        // property on either side: the domain entity keeps a bare Guid, which is what kept
        // Tenant out of every aggregate, while the database still refuses a TenantId that
        // points at nothing. Cascade, because a business's data goes when the business does.
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => new { t.TenantId, t.ResourceId, t.StartUtc, t.EndUtc });
    }
}

public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Bookings");

        builder.Property(b => b.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(b => b.CustomerEmail).HasMaxLength(256).IsRequired();
        builder.Property(b => b.CustomerPhone).HasMaxLength(32);
        builder.Property(b => b.Notes).HasMaxLength(2000);
        builder.Property(b => b.ManageToken).HasMaxLength(64).IsRequired();
        builder.Property(b => b.CancellationReason).HasMaxLength(500);

        builder.HasOne(b => b.Resource)
            .WithMany()
            .HasForeignKey(b => b.ResourceId)
            // A resource with history cannot be deleted; deactivate it instead.
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(b => b.Service)
            .WithMany()
            .HasForeignKey(b => b.ServiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_booking_period_ordered", "\"EndUtc\" > \"StartUtc\"");

            // The blocked window is the appointment plus its buffers, so it must contain it.
            t.HasCheckConstraint(
                "ck_booking_blocked_contains_appointment",
                "\"BlockedStartUtc\" <= \"StartUtc\" AND \"BlockedEndUtc\" >= \"EndUtc\"");
        });


        // Referential integrity for the tenant column. Configured without a navigation
        // property on either side: the domain entity keeps a bare Guid, which is what kept
        // Tenant out of every aggregate, while the database still refuses a TenantId that
        // points at nothing. Cascade, because a business's data goes when the business does.
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        // The customer's "manage my booking" link is looked up by token alone, across
        // tenants, so it is globally unique.
        builder.HasIndex(b => b.ManageToken).IsUnique();

        // The hot path: load everything occupying a resource over a date window.
        builder.HasIndex(b => new { b.TenantId, b.ResourceId, b.BlockedStartUtc, b.BlockedEndUtc });

        // The dashboard's day and week views.
        builder.HasIndex(b => new { b.TenantId, b.StartUtc });

        // "Have I been here before?" and duplicate-submission checks.
        builder.HasIndex(b => new { b.TenantId, b.CustomerEmail });
    }
}
