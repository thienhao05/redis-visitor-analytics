using redis_visitor_analytics.domain.abstractions.aggregates;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class Page : AggregateRoot<Guid>, IAuditableEntity
{
    public string Path { get; set; } = string.Empty;

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
