using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlugPlay.Domain.Tenancy;

namespace PlugPlay.Infrastructure.Persistence.Configurations;

public sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Tenants");

        builder.Property(t => t.Name).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Slug).HasMaxLength(64).IsRequired();
        builder.Property(t => t.TimeZoneId).HasMaxLength(64).IsRequired();
        builder.Property(t => t.ContactEmail).HasMaxLength(256);

        // Drives the hosted booking page URL, so it has to be unique and fast to look up.
        builder.HasIndex(t => t.Slug).IsUnique();
    }
}

public sealed class TenantMemberConfiguration : IEntityTypeConfiguration<TenantMember>
{
    public void Configure(EntityTypeBuilder<TenantMember> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TenantMembers");

        builder.HasOne(m => m.Tenant)
            .WithMany(t => t.Members)
            .HasForeignKey(m => m.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        // One membership row per user per tenant; the role lives on the row itself.
        builder.HasIndex(m => new { m.TenantId, m.UserId }).IsUnique();

        // "Which businesses can I administer?" on every dashboard page load.
        builder.HasIndex(m => m.UserId);
    }
}

public sealed class WidgetKeyConfiguration : IEntityTypeConfiguration<WidgetKey>
{
    public void Configure(EntityTypeBuilder<WidgetKey> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("WidgetKeys");

        builder.Property(k => k.Key).HasMaxLength(64).IsRequired();

        // Postgres text[]. The allow-list is small and always read whole, so a column
        // beats a join table.
        builder.Property(k => k.AllowedOrigins)
            .HasColumnType("text[]")
            .IsRequired();

        builder.HasOne(k => k.Tenant)
            .WithMany()
            .HasForeignKey(k => k.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        // Every public request resolves its tenant through this lookup, and does so with
        // the tenant filter bypassed, so the key has to be unique across all tenants.
        builder.HasIndex(k => k.Key).IsUnique();

        builder.Ignore(k => k.IsActive);
    }
}
