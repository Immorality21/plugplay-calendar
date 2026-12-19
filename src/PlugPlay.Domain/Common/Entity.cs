namespace PlugPlay.Domain.Common;

/// <summary>Base for every persisted entity. Ids are client-generated UUIDv7 so that
/// the API can return an id without a database round trip and inserts stay index-friendly.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>Marks an entity that belongs to exactly one tenant. Every such entity is
/// filtered by <c>TenantId</c> through an EF Core global query filter, so a missing
/// <c>WHERE</c> clause cannot leak one company's bookings into another's.</summary>
public interface ITenantScoped
{
    Guid TenantId { get; set; }
}
