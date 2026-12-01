using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using redis_visitor_analytics.domain.entities;
using redis_visitor_analytics.persistence.constants;

namespace redis_visitor_analytics.persistence.configurations;

public class OnlineSnapshotConfiguration : IEntityTypeConfiguration<OnlineSnapshot>
{
    public void Configure(EntityTypeBuilder<OnlineSnapshot> builder)
    {
        builder.ToTable(TableNames.OnlineSnapshot, t =>
            t.HasCheckConstraint("CK_OnlineSnapshot_OnlineCount", "\"OnlineCount\" >= 0"));
        builder.HasKey(x => x.Id).HasName("PK_OnlineSnapshot");
        builder.HasIndex(x => x.CapturedAtUtc).HasDatabaseName("IX_OnlineSnapshot_CapturedAtUtc");
    }
}
