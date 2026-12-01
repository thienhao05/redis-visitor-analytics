namespace redis_visitor_analytics.domain.abstractions.events;

public interface IDomainEvent
{
    public Guid IdEvent { get; init; } //get only
}
