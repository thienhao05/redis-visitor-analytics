using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using redis_visitor_analytics.domain.abstractions.entities;

namespace redis_visitor_analytics.persistence.interceptors;

// Chuyển lệnh xoá thành soft delete: IsDeleted = true, ModifiedOnUtc = now.
public sealed class DeleteAuditableEntitiesInterceptor(TimeProvider timeProvider) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is null) return base.SavingChangesAsync(eventData, result, cancellationToken);

        var now = timeProvider.GetUtcNow();
        foreach (var entry in eventData.Context.ChangeTracker.Entries<IAuditableEntity>().ToList())
        {
            if (entry is { State: EntityState.Deleted, Entity: Entity<Guid> entity })
            {
                entry.State = EntityState.Modified;
                entity.IsDeleted = true;
                entry.Entity.ModifiedOnUtc = now;
            }
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
