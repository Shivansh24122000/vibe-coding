using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class RequisitionConfiguration :
    IEntityTypeConfiguration<HiringRequisition>,
    IEntityTypeConfiguration<RequisitionSkill>,
    IEntityTypeConfiguration<RequisitionApproval>
{
    public void Configure(EntityTypeBuilder<HiringRequisition> builder)
    {
        builder.ToTable("HiringRequisitions", table =>
        {
            table.HasCheckConstraint(
                "CK_HiringRequisitions_RequestNo_NotBlank",
                "LEN(LTRIM(RTRIM([RequestNo]))) > 0");
            table.HasCheckConstraint("CK_HiringRequisitions_VacancyCount_Positive", "[VacancyCount] > 0");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Experience_Range",
                "[MinExperienceMonths] >= 0 AND [MaxExperienceMonths] >= [MinExperienceMonths]");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Salary_Range",
                "[SalaryMin] >= 0 AND [SalaryMax] > 0 AND [SalaryMax] >= [SalaryMin]");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Currency_Format",
                "LEN([Currency]) = 3 AND [Currency] = UPPER([Currency]) AND [Currency] NOT LIKE '%[^A-Z]%'");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Status",
                "[Status] IN ('Draft', 'Submitted', 'Returned', 'Approved', 'Rejected', 'Cancelled')");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Priority",
                "[Priority] IN ('Low', 'Medium', 'High', 'Urgent')");
            table.HasCheckConstraint(
                "CK_HiringRequisitions_Reason_NotBlank",
                "LEN(LTRIM(RTRIM([Reason]))) > 0");
            table.HasCheckConstraint("CK_HiringRequisitions_RequestVersion_Positive", "[RequestVersion] > 0");
        });

        builder.HasKey(requisition => requisition.RequisitionId);
        builder.Property(requisition => requisition.RequestNo).HasMaxLength(40).IsUnicode(false);
        builder.Property(requisition => requisition.Priority).HasMaxLength(20).IsUnicode(false);
        builder.Property(requisition => requisition.Status).HasMaxLength(20).IsUnicode(false);
        builder.Property(requisition => requisition.Reason).HasMaxLength(1000);
        builder.Property(requisition => requisition.ExpectedJoiningDate).HasColumnType("date");
        builder.HasIndex(requisition => requisition.RequestNo).IsUnique();
        builder.HasIndex(requisition => requisition.DepartmentId);
        builder.HasIndex(requisition => requisition.DesignationId);
        builder.HasIndex(requisition => requisition.EmploymentTypeId);
        builder.HasIndex(requisition => requisition.RequestedByEmployeeId);
        builder.HasIndex(requisition => new { requisition.Status, requisition.CreatedAtUtc });

        builder.HasOne<Department>().WithMany().HasForeignKey(requisition => requisition.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Designation>().WithMany().HasForeignKey(requisition => requisition.DesignationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmploymentType>().WithMany().HasForeignKey(requisition => requisition.EmploymentTypeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeProfile>().WithMany().HasForeignKey(requisition => requisition.RequestedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
        OrganizationConfiguration.ConfigureAuditActors(builder);
    }

    public void Configure(EntityTypeBuilder<RequisitionSkill> builder)
    {
        builder.ToTable("RequisitionSkills");
        builder.HasKey(item => new { item.RequisitionId, item.SkillId });
        builder.Property(item => item.Required).HasDefaultValue(true);
        builder.HasIndex(item => item.SkillId);
        builder.HasOne<HiringRequisition>().WithMany(requisition => requisition.Skills)
            .HasForeignKey(item => item.RequisitionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Skill>().WithMany().HasForeignKey(item => item.SkillId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RequisitionApproval> builder)
    {
        builder.ToTable("RequisitionApprovals", table =>
        {
            table.HasCheckConstraint("CK_RequisitionApprovals_RequestVersion_Positive", "[RequestVersion] > 0");
            table.HasCheckConstraint(
                "CK_RequisitionApprovals_Decision",
                "[Decision] IN ('Submitted', 'Approved', 'Returned', 'Rejected', 'Cancelled')");
            table.HasCheckConstraint(
                "CK_RequisitionApprovals_ReasonRequired",
                "([Decision] NOT IN ('Returned', 'Rejected', 'Cancelled')) OR ([Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0)");
        });

        builder.HasKey(approval => approval.ApprovalId);
        builder.Property(approval => approval.Decision).HasMaxLength(20).IsUnicode(false);
        builder.Property(approval => approval.Reason).HasMaxLength(1000);
        builder.HasIndex(approval => approval.RequisitionId);
        builder.HasIndex(approval => approval.ActorUserId);
        builder.HasIndex(approval => new { approval.RequisitionId, approval.ActedAtUtc });
        builder.HasOne<HiringRequisition>().WithMany(requisition => requisition.Approvals)
            .HasForeignKey(approval => approval.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<HireFlowUser>().WithMany().HasForeignKey(approval => approval.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
