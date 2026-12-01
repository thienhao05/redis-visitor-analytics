using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using redis_visitor_analytics.domain.entities;
using redis_visitor_analytics.persistence.constants;

namespace redis_visitor_analytics.persistence.configurations;

public class PageViewEventConfiguration : IEntityTypeConfiguration<PageViewEvent>
{
    public void Configure(EntityTypeBuilder<PageViewEvent> builder)
    {
        builder.ToTable(TableNames.PageViewEvent);
        builder.HasKey(x => x.Id).HasName("PK_PageViewEvent");
        builder.Property(x => x.VisitorId).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => new { x.PageId, x.ViewedAtUtc }).HasDatabaseName("IX_PageViewEvent_PageId_ViewedAtUtc");
        builder.HasIndex(x => x.ViewedAtUtc).HasDatabaseName("IX_PageViewEvent_ViewedAtUtc");
        builder.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId)
            .HasConstraintName("FK_PageViewEvent_Page").OnDelete(DeleteBehavior.Cascade);
    }
}
