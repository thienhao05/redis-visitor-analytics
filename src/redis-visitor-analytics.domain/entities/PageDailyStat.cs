using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.domain.entities;

public sealed class PageDailyStat : Entity<Guid>
{
    public DateOnly Date { get; set; }
    public Guid PageId { get; set; }
    public decimal Views { get; set; }

    public DateTimeOffset CreatedOnUtc { get; set; }
    public DateTimeOffset? ModifiedOnUtc { get; set; }
}
