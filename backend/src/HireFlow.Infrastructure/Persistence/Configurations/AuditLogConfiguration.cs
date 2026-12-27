using HireFlow.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", table =>
        {
            table.HasCheckConstraint("CK_AuditLogs_Action_NotBlank", "LEN(LTRIM(RTRIM([Action]))) > 0");
            table.HasCheckConstraint("CK_AuditLogs_ObjectType_NotBlank", "LEN(LTRIM(RTRIM([ObjectType]))) > 0");
            table.HasCheckConstraint("CK_AuditLogs_ObjectId_NotBlank", "LEN(LTRIM(RTRIM([ObjectId]))) > 0");
            table.HasCheckConstraint("CK_AuditLogs_TraceId_NotBlank", "LEN(LTRIM(RTRIM([TraceId]))) > 0");
        });

        builder.HasKey(x => x.AuditId);
        builder.Property(x => x.AuditId).UseIdentityColumn();
        builder.Property(x => x.ActorUserId).HasColumnType("uniqueidentifier");
        builder.Property(x => x.ObjectType).HasMaxLength(80).IsUnicode(false).IsRequired();
        builder.Property(x => x.ObjectId).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(80).IsUnicode(false).IsRequired();
        builder.Property(x => x.FromState).HasMaxLength(40).IsUnicode(false);
        builder.Property(x => x.ToState).HasMaxLength(40).IsUnicode(false);
        builder.Property(x => x.ReasonCode).HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.TraceId).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.OccurredAtUtc).IsRequired().HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(x => new { x.ObjectType, x.ObjectId, x.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_Object_OccurredAt");
        builder.HasIndex(x => x.OccurredAtUtc)
            .HasDatabaseName("IX_AuditLogs_OccurredAt");
    }
}
