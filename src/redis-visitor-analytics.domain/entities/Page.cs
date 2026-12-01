using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public class Page : Entity<Guid>, IAuditableEntity
{
    public string Path { get; set; } = string.Empty;

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
