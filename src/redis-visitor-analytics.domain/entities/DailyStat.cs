using redis_visitor_analytics.domain.abstractions.aggregates;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class DailyStat : AggregateRoot<Guid>, IAuditableEntity
{
    public DateOnly Date { get; set; }
    public decimal PageViews { get; set; }
    public decimal UniqueVisitors { get; set; }
    public decimal PeakOnline { get; set; }
    public string? TopPagesJson { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
