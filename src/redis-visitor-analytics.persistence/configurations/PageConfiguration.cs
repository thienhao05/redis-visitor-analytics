using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using redis_visitor_analytics.domain.entities;
using redis_visitor_analytics.persistence.constants;

namespace redis_visitor_analytics.persistence.configurations;

public class PageConfiguration : IEntityTypeConfiguration<Page>
{
    public void Configure(EntityTypeBuilder<Page> builder)
    {
        builder.ToTable(TableNames.Page);
        builder.HasKey(x => x.Id).HasName("PK_Page");
        builder.Property(x => x.Path).HasMaxLength(256).IsRequired();
        builder.HasIndex(x => x.Path).IsUnique().HasDatabaseName("UX_Page_Path");
    }
}
