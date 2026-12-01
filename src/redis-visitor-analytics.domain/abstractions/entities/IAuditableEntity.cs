namespace redis_visitor_analytics.domain.abstractions.entities;

public interface IAuditableEntity
{
    DateTimeOffset CreatedOnUtc { get; set; }
    DateTimeOffset? ModifiedOnUtc { get; set; }
}
