using redis_visitor_analytics.domain.abstractions.aggregates;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class PageViewEvent : AggregateRoot<Guid>, IAuditableEntity
{
    public Guid PageId { get; set; }
    public Page Page { get; set; } = default!;
    public string VisitorId { get; set; } = string.Empty;
    public DateTimeOffset ViewedAtUtc { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
