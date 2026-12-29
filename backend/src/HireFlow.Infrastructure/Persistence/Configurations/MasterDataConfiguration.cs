using HireFlow.Domain.Common;
using HireFlow.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class MasterDataConfiguration :
    IEntityTypeConfiguration<Location>,
    IEntityTypeConfiguration<Skill>,
    IEntityTypeConfiguration<EmploymentType>,
    IEntityTypeConfiguration<WorkMode>,
    IEntityTypeConfiguration<InterviewType>,
    IEntityTypeConfiguration<RejectionReason>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        ConfigureMaster(builder, "Locations", nameof(Location.LocationId));
        builder.HasIndex(item => item.Name).IsUnique();
    }

    public void Configure(EntityTypeBuilder<Skill> builder)
    {
        ConfigureMaster(builder, "Skills", nameof(Skill.SkillId));
        builder.Property(item => item.NormalizedName).HasMaxLength(200);
        builder.HasIndex(item => item.NormalizedName).IsUnique();
    }

    public void Configure(EntityTypeBuilder<EmploymentType> builder) =>
        ConfigureCodedMaster(builder, "EmploymentTypes", nameof(EmploymentType.EmploymentTypeId));

    public void Configure(EntityTypeBuilder<WorkMode> builder) =>
        ConfigureCodedMaster(builder, "WorkModes", nameof(WorkMode.WorkModeId));

    public void Configure(EntityTypeBuilder<InterviewType> builder) =>
        ConfigureCodedMaster(builder, "InterviewTypes", nameof(InterviewType.InterviewTypeId));

    public void Configure(EntityTypeBuilder<RejectionReason> builder) =>
        ConfigureCodedMaster(builder, "RejectionReasons", nameof(RejectionReason.RejectionReasonId));

    private static void ConfigureMaster<TEntity>(EntityTypeBuilder<TEntity> builder, string table, string key)
        where TEntity : AuditableEntity, IMasterValue
    {
        builder.ToTable(table);
        builder.HasKey(key);
        builder.Property(item => item.Name).HasMaxLength(100);
        OrganizationConfiguration.ConfigureAuditActors(builder);
    }

    private static void ConfigureCodedMaster<TEntity>(EntityTypeBuilder<TEntity> builder, string table, string key)
        where TEntity : AuditableEntity, ICodedMasterValue
    {
        ConfigureMaster(builder, table, key);
        builder.Property(item => item.Code).HasMaxLength(40).IsUnicode(false);
        builder.HasIndex(item => item.Code).IsUnique();
    }
}
