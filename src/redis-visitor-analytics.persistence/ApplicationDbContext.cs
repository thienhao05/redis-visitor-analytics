using Microsoft.EntityFrameworkCore;
using redis_visitor_analytics.domain.entities;

namespace redis_visitor_analytics.persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<Page> Pages => Set<Page>();
    public DbSet<DailyStat> DailyStats => Set<DailyStat>();
    public DbSet<PageDailyStat> PageDailyStats => Set<PageDailyStat>();
    public DbSet<PageViewEvent> PageViewEvents => Set<PageViewEvent>();
    public DbSet<OnlineSnapshot> OnlineSnapshots => Set<OnlineSnapshot>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(AssemblyReference.Assembly);
    }
}
