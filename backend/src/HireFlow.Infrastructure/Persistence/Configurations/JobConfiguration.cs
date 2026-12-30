using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class JobConfiguration :
    IEntityTypeConfiguration<JobOpening>,
    IEntityTypeConfiguration<JobSkill>,
    IEntityTypeConfiguration<JobRecruiter>
{
    public void Configure(EntityTypeBuilder<JobOpening> builder)
    {
        builder.ToTable("JobOpenings", table =>
        {
            table.HasCheckConstraint("CK_JobOpenings_JobNo_NotBlank", "LEN(LTRIM(RTRIM([JobNo]))) > 0");
            table.HasCheckConstraint("CK_JobOpenings_Slug_NotBlank", "LEN(LTRIM(RTRIM([Slug]))) > 0");
            table.HasCheckConstraint("CK_JobOpenings_Title_NotBlank", "LEN(LTRIM(RTRIM([Title]))) > 0");
            table.HasCheckConstraint("CK_JobOpenings_Description_NotBlank", "LEN(LTRIM(RTRIM([Description]))) > 0");
            table.HasCheckConstraint("CK_JobOpenings_AllocatedVacancies_Positive", "[AllocatedVacancies] > 0");
            table.HasCheckConstraint(
                "CK_JobOpenings_Status",
                "[Status] IN ('Draft', 'Published', 'OnHold', 'Closed', 'Cancelled')");
        });

        builder.HasKey(job => job.JobId);
        builder.Property(job => job.JobNo).HasMaxLength(40).IsUnicode(false);
        builder.Property(job => job.Slug).HasMaxLength(160).IsUnicode(false);
        builder.Property(job => job.Title).HasMaxLength(200);
        builder.Property(job => job.Description).HasMaxLength(4000);
        builder.Property(job => job.Status).HasMaxLength(20).IsUnicode(false);
        builder.HasIndex(job => job.JobNo).IsUnique();
        builder.HasIndex(job => job.Slug).IsUnique();
        builder.HasIndex(job => job.RequisitionId);
        builder.HasIndex(job => job.LocationId);
        builder.HasIndex(job => job.WorkModeId);
        builder.HasIndex(job => new { job.RequisitionId, job.Status })
            .HasDatabaseName("IX_JobOpenings_Requisition_Status");
        builder.HasIndex(job => new { job.Status, job.DeadlineUtc, job.PublishedAtUtc, job.JobId })
            .HasDatabaseName("IX_JobOpenings_PublicListing");

        builder.HasOne<HiringRequisition>().WithMany().HasForeignKey(job => job.RequisitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(job => job.LocationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkMode>().WithMany().HasForeignKey(job => job.WorkModeId)
            .OnDelete(DeleteBehavior.Restrict);
        OrganizationConfiguration.ConfigureAuditActors(builder);
    }

    public void Configure(EntityTypeBuilder<JobSkill> builder)
    {
        builder.ToTable("JobSkills");
        builder.HasKey(item => new { item.JobId, item.SkillId });
        builder.Property(item => item.Required).HasDefaultValue(true);
        builder.HasIndex(item => item.SkillId);
        builder.HasOne<JobOpening>().WithMany(job => job.Skills)
            .HasForeignKey(item => item.JobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Skill>().WithMany().HasForeignKey(item => item.SkillId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<JobRecruiter> builder)
    {
        builder.ToTable("JobRecruiters");
        builder.HasKey(item => new { item.JobId, item.EmployeeId });
        builder.HasIndex(item => item.EmployeeId);
        builder.HasOne<JobOpening>().WithMany(job => job.Recruiters)
            .HasForeignKey(item => item.JobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<EmployeeProfile>().WithMany().HasForeignKey(item => item.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
