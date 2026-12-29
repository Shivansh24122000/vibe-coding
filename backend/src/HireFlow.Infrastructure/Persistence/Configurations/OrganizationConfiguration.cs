using HireFlow.Domain.Common;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationConfiguration :
    IEntityTypeConfiguration<Department>,
    IEntityTypeConfiguration<Designation>,
    IEntityTypeConfiguration<EmployeeProfile>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments");
        builder.HasKey(department => department.DepartmentId);
        builder.Property(department => department.Code).HasMaxLength(40).IsUnicode(false);
        builder.Property(department => department.Name).HasMaxLength(100);
        builder.HasIndex(department => department.Code).IsUnique();
        ConfigureAuditActors(builder);
    }

    public void Configure(EntityTypeBuilder<Designation> builder)
    {
        builder.ToTable("Designations");
        builder.HasKey(designation => designation.DesignationId);
        builder.Property(designation => designation.Name).HasMaxLength(100);
        builder.HasIndex(designation => designation.Name).IsUnique();
        ConfigureAuditActors(builder);
    }

    public void Configure(EntityTypeBuilder<EmployeeProfile> builder)
    {
        builder.ToTable("EmployeeProfiles");
        builder.HasKey(employee => employee.EmployeeId);
        builder.Property(employee => employee.EmployeeCode).HasMaxLength(40).IsUnicode(false);
        builder.Property(employee => employee.FullName).HasMaxLength(150);
        builder.HasIndex(employee => employee.EmployeeCode).IsUnique();
        builder.HasOne<HireFlowUser>().WithOne().HasForeignKey<EmployeeProfile>(employee => employee.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(employee => employee.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Designation>().WithMany().HasForeignKey(employee => employee.DesignationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeProfile>().WithMany().HasForeignKey(employee => employee.ManagerId)
            .OnDelete(DeleteBehavior.Restrict);
        ConfigureAuditActors(builder);
    }

    internal static void ConfigureAuditActors<TEntity>(EntityTypeBuilder<TEntity> builder)
        where TEntity : AuditableEntity
    {
        builder.HasOne<HireFlowUser>().WithMany().HasForeignKey(entity => entity.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<HireFlowUser>().WithMany().HasForeignKey(entity => entity.UpdatedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
