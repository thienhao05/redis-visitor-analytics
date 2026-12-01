using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using redis_visitor_analytics.domain.abstractions.repositories;
using redis_visitor_analytics.domain.entities;

namespace redis_visitor_analytics.persistence.repositories;

public class EfUnitOfWork(
    ApplicationDbContext context,
    IRepositoryBase<Page, Guid> pageRepository,
    IRepositoryBase<DailyStat, Guid> dailyStatRepository,
    IRepositoryBase<PageDailyStat, Guid> pageDailyStatRepository,
    IRepositoryBase<PageViewEvent, Guid> pageViewEventRepository,
    IRepositoryBase<OnlineSnapshot, Guid> onlineSnapshotRepository) : IUnitOfWork
{
    private IDbContextTransaction? _transaction;

    public IRepositoryBase<Page, Guid> PageRepository => pageRepository;
    public IRepositoryBase<DailyStat, Guid> DailyStatRepository => dailyStatRepository;
    public IRepositoryBase<PageDailyStat, Guid> PageDailyStatRepository => pageDailyStatRepository;
    public IRepositoryBase<PageViewEvent, Guid> PageViewEventRepository => pageViewEventRepository;
    public IRepositoryBase<OnlineSnapshot, Guid> OnlineSnapshotRepository => onlineSnapshotRepository;

    public async Task BeginTransactionAsync(CancellationToken cancellationToken)
    {
        _transaction ??= await context.Database.BeginTransactionAsync(cancellationToken);
    }

    public async Task<int> CompleteAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await context.SaveChangesAsync(cancellationToken);
            if (_transaction is not null)
            {
                await _transaction.CommitAsync(cancellationToken);
                await _transaction.DisposeAsync();
                _transaction = null;
            }
            return result;
        }
        catch
        {
            await RollbackAsync();
            throw;
        }
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    public async Task RollbackAsync()
    {
        if (_transaction is null) return;
        try { await _transaction.RollbackAsync(); }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await RollbackAsync();
        await context.DisposeAsync();
    }
}
