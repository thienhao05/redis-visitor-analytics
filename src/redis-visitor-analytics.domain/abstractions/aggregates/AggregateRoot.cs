using redis_visitor_analytics.domain.abstractions.entities;
using redis_visitor_analytics.domain.abstractions.events;

namespace redis_visitor_analytics.domain.abstractions.aggregates;

public abstract class AggregateRoot<T> : Entity<T>, IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void RaiseDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
