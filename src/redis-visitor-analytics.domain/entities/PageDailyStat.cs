using redis_visitor_analytics.domain.abstractions.aggregates;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class PageDailyStat : AggregateRoot<Guid>, IAuditableEntity
{
    public DateOnly Date { get; set; }
    public Guid PageId { get; set; }
    public Page Page { get; set; } = default!;
    public decimal Views { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
