namespace redis_visitor_analytics.domain.abstractions.entities;

public interface IEntity<T>
{
    T Id { get; set; }
}
