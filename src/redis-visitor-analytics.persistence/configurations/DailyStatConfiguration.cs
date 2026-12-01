using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using redis_visitor_analytics.domain.entities;
using redis_visitor_analytics.persistence.constants;

namespace redis_visitor_analytics.persistence.configurations;

public class DailyStatConfiguration : IEntityTypeConfiguration<DailyStat>
{
    public void Configure(EntityTypeBuilder<DailyStat> builder)
    {
        builder.ToTable(TableNames.DailyStat, t =>
        {
            t.HasCheckConstraint("CK_DailyStat_PageViews", "\"PageViews\" >= 0");
            t.HasCheckConstraint("CK_DailyStat_UniqueVisitors", "\"UniqueVisitors\" >= 0");
            t.HasCheckConstraint("CK_DailyStat_PeakOnline", "\"PeakOnline\" >= 0");
        });
        builder.HasKey(x => x.Id).HasName("PK_DailyStat");
        builder.HasIndex(x => x.Date).IsUnique().HasDatabaseName("UX_DailyStat_Date");
        builder.Property(x => x.TopPagesJson).HasColumnType("text");
    }
}
