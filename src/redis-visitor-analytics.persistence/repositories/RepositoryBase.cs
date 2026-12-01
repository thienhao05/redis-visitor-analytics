using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using redis_visitor_analytics.domain.abstractions.entities;
using redis_visitor_analytics.domain.abstractions.repositories;

namespace redis_visitor_analytics.persistence.repositories;

public class RepositoryBase<TEntity, TKey>(ApplicationDbContext dbContext) : IRepositoryBase<TEntity, TKey>
    where TEntity : Entity<TKey>
{
    public IQueryable<TEntity> FindAll(Expression<Func<TEntity, bool>>? predicate = null,
        params Expression<Func<TEntity, object>>[]? includeProperties)
    {
        IQueryable<TEntity> items = dbContext.Set<TEntity>().AsNoTracking();
        if (includeProperties is not null)
            foreach (var include in includeProperties)
                items = items.Include(include);
        return predicate is null ? items : items.Where(predicate);
    }

    public async Task<TEntity?> FindByIdAsync(TKey id, CancellationToken cancellationToken = default,
        params Expression<Func<TEntity, object>>[] includeProperties)
        => await FindAll(null, includeProperties).AsTracking()
            .SingleOrDefaultAsync(x => x.Id!.Equals(id), cancellationToken);

    public async Task<TEntity?> FindSingleAsync(Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default, params Expression<Func<TEntity, object>>[] includeProperties)
        => await FindAll(predicate, includeProperties).AsTracking().SingleOrDefaultAsync(cancellationToken);

    public void Add(TEntity entity) => dbContext.Add(entity);
    public void AddRange(IEnumerable<TEntity> entities) => dbContext.AddRange(entities);
    public void Update(TEntity entity) => dbContext.Set<TEntity>().Update(entity);
    public void UpdateRange(IEnumerable<TEntity> entities) => dbContext.UpdateRange(entities);
    public void Remove(TEntity entity) => dbContext.Set<TEntity>().Remove(entity);
    public void RemoveMultiple(List<TEntity> entities) => dbContext.Set<TEntity>().RemoveRange(entities);
}
