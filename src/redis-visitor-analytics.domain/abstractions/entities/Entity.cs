namespace redis_visitor_analytics.domain.abstractions.entities;

public abstract class Entity<T> : IEntity<T>
{
    public T Id { get; set; } = default!;
    public bool IsDeleted { get; set; }
}
