using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlugPlay.Domain.Catalog;
using PlugPlay.Domain.Tenancy;

namespace PlugPlay.Infrastructure.Persistence.Configurations;

public sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Services");

        builder.Property(s => s.Name).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Description).HasMaxLength(2000);
        builder.Property(s => s.Color).HasMaxLength(9).IsRequired();


        // Referential integrity for the tenant column. Configured without a navigation
        // property on either side: the domain entity keeps a bare Guid, which is what kept
        // Tenant out of every aggregate, while the database still refuses a TenantId that
        // points at nothing. Cascade, because a business's data goes when the business does.
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.TenantId, s.IsActive });
    }
}
