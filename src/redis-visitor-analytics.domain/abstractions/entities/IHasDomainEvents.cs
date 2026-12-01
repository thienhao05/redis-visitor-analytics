using redis_visitor_analytics.domain.abstractions.events;

namespace redis_visitor_analytics.domain.abstractions.entities;

public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
