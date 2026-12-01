using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public class PageViewEvent : Entity<Guid>, IAuditableEntity
{
    public Guid PageId { get; set; }
    public string VisitorId { get; set; } = string.Empty;
    public DateTimeOffset ViewedAtUtc { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
