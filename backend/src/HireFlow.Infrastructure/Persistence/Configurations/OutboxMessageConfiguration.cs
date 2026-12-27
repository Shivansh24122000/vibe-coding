using HireFlow.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages", table =>
        {
            table.HasCheckConstraint(
                "CK_OutboxMessages_Status",
                "[Status] IN ('Pending', 'Processing', 'Processed', 'Failed')");
            table.HasCheckConstraint("CK_OutboxMessages_Attempts_NonNegative", "[Attempts] >= 0");
            table.HasCheckConstraint("CK_OutboxMessages_PayloadJson", "ISJSON([PayloadJson]) = 1");
        });

        builder.HasKey(x => x.EventId);
        builder.Property(x => x.EventId).ValueGeneratedNever();
        builder.Property(x => x.EventKey).HasMaxLength(200).IsUnicode(false).IsRequired();
        builder.Property(x => x.EventType).HasMaxLength(200).IsUnicode(false).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.PayloadJson).IsUnicode(true).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(20).IsUnicode(false).HasDefaultValue(OutboxMessageStatus.Pending).IsRequired();
        builder.Property(x => x.Attempts).HasDefaultValue(0).IsRequired();
        builder.Property(x => x.NextAttemptUtc).IsRequired();
        builder.Property(x => x.LeaseUntilUtc);
        builder.Property(x => x.CreatedAtUtc).IsRequired().HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(x => x.EventKey)
            .IsUnique()
            .HasDatabaseName("UQ_OutboxMessages_EventKey");
        builder.HasIndex(x => new { x.Status, x.NextAttemptUtc, x.LeaseUntilUtc })
            .HasDatabaseName("IX_OutboxMessages_Poll");
    }
}
