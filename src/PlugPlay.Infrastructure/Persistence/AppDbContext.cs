using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PlugPlay.Domain.Common;
using PlugPlay.Infrastructure.Identity;
using PlugPlay.Infrastructure.Tenancy;

namespace PlugPlay.Infrastructure.Persistence;

/// <summary>The single database context: application tables and ASP.NET Core Identity
/// share one context so that "create a tenant and its owner" is one transaction.</summary>
/// <remarks>
/// There are no <c>DbSet</c> properties. Entity types reach the model through
/// <see cref="ModelBuilder.ApplyConfigurationsFromAssembly"/>, which registers every
/// <c>IEntityTypeConfiguration</c> in this assembly, so callers use <c>Set&lt;T&gt;()</c>
/// and adding a table means adding one configuration class and nothing else. The
/// alternative is a property list that grows with the schema and has to be kept in step
/// with it by hand.
/// </remarks>
public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<AppUser, AppRole, Guid>(options)
{
    private readonly ITenantContext _tenantContext = tenantContext;

    private static readonly MethodInfo ApplyTenantFilterMethod = typeof(AppDbContext)
        .GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        ApplyTenantFilters(builder);
    }

    /// <summary>Attaches a <c>WHERE "TenantId" = @tenant</c> to every tenant-scoped entity.</summary>
    /// <remarks>
    /// Done by reflection rather than per-entity so that adding a new tenant-scoped table
    /// cannot forget it. When no tenant is established the comparison is against NULL,
    /// which matches no row: the failure mode of a missing tenant is an empty result,
    /// never another company's data. Code that legitimately spans tenants (sign-up,
    /// sync jobs) must say so with <c>IgnoreQueryFilters()</c>.
    /// </remarks>
    private void ApplyTenantFilters(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (!typeof(ITenantScoped).IsAssignableFrom(entityType.ClrType))
            {
                continue;
            }

            ApplyTenantFilterMethod
                .MakeGenericMethod(entityType.ClrType)
                .Invoke(this, [builder]);
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder builder)
        where TEntity : class, ITenantScoped
    {
        Expression<Func<TEntity, bool>> filter =
            entity => entity.TenantId == _tenantContext.TenantId;

        builder.Entity<TEntity>().HasQueryFilter(filter);
    }

    /// <summary>Stamps <c>TenantId</c> and timestamps so handlers need not remember to.</summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampEntities();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        StampEntities();
        return base.SaveChanges();
    }

    private void StampEntities()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Added && entry.Entity is ITenantScoped scoped && scoped.TenantId == Guid.Empty)
            {
                scoped.TenantId = _tenantContext.TenantId
                    ?? throw new InvalidOperationException(
                        $"Cannot insert {entry.Entity.GetType().Name} without a tenant. Either resolve a " +
                        "tenant for this request or set TenantId explicitly on the entity.");
            }

            if (entry.Entity is Entity tracked)
            {
                if (entry.State is EntityState.Added)
                {
                    tracked.CreatedAt = now;
                }
                else if (entry.State is EntityState.Modified)
                {
                    tracked.UpdatedAt = now;
                }
            }
        }
    }
}
