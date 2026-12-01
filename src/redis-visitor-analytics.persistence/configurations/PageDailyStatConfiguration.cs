using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using redis_visitor_analytics.domain.entities;
using redis_visitor_analytics.persistence.constants;

namespace redis_visitor_analytics.persistence.configurations;

public class PageDailyStatConfiguration : IEntityTypeConfiguration<PageDailyStat>
{
    public void Configure(EntityTypeBuilder<PageDailyStat> builder)
    {
        builder.ToTable(TableNames.PageDailyStat, t =>
            t.HasCheckConstraint("CK_PageDailyStat_Views", "\"Views\" >= 0"));
        builder.HasKey(x => x.Id).HasName("PK_PageDailyStat");
        builder.HasIndex(x => new { x.Date, x.PageId }).IsUnique().HasDatabaseName("UX_PageDailyStat_Date_PageId");
        builder.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId)
            .HasConstraintName("FK_PageDailyStat_Page").OnDelete(DeleteBehavior.Cascade);
    }
}
