using redis_visitor_analytics.domain.abstractions.aggregates;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class OnlineSnapshot : AggregateRoot<Guid>, IAuditableEntity
{
    public DateTimeOffset CapturedAtUtc { get; set; }
    public decimal OnlineCount { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
