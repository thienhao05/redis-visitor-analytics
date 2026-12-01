using redis_visitor_analytics.domain.entities;

namespace redis_visitor_analytics.domain.abstractions.repositories;

public interface IUnitOfWork : IAsyncDisposable
{
    IRepositoryBase<Page, Guid> PageRepository { get; }
    IRepositoryBase<DailyStat, Guid> DailyStatRepository { get; }
    IRepositoryBase<PageDailyStat, Guid> PageDailyStatRepository { get; }
    IRepositoryBase<PageViewEvent, Guid> PageViewEventRepository { get; }
    IRepositoryBase<OnlineSnapshot, Guid> OnlineSnapshotRepository { get; }

    Task BeginTransactionAsync(CancellationToken cancellationToken);
    Task<int> CompleteAsync(CancellationToken cancellationToken);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
    Task RollbackAsync();
}
