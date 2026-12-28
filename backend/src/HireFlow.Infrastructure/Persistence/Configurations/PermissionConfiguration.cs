using HireFlow.Application.Authorization;
using HireFlow.Infrastructure.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

public sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions");
        builder.HasKey(permission => permission.PermissionId);
        builder.Property(permission => permission.PermissionId).ValueGeneratedNever();
        builder.Property(permission => permission.Code)
            .HasColumnType("varchar(80)")
            .HasMaxLength(80)
            .IsUnicode(false)
            .IsRequired();
        builder.Property(permission => permission.Description).HasMaxLength(250).IsRequired();
        builder.Property(permission => permission.IsActive).HasDefaultValue(true);
        builder.HasIndex(permission => permission.Code).IsUnique().HasDatabaseName("UQ_Permissions_Code");

        builder.HasData(PermissionCatalog.Definitions.Select(definition => new Permission
        {
            PermissionId = definition.Id,
            Code = definition.Code,
            Description = definition.Description,
            IsActive = true,
        }));
    }
}

public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermissions");
        builder.HasKey(mapping => new { mapping.RoleId, mapping.PermissionId });
        builder.Property(mapping => mapping.RoleId).HasConversion<Guid>();
        builder.HasOne(mapping => mapping.Permission)
            .WithMany()
            .HasForeignKey(mapping => mapping.PermissionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Microsoft.AspNetCore.Identity.IdentityRole<Guid>>()
            .WithMany()
            .HasForeignKey(mapping => mapping.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(mapping => mapping.PermissionId);

        var roleIds = RoleSeedData.RoleIds;
        var permissionIds = PermissionCatalog.Definitions.ToDictionary(
            definition => definition.Code, definition => definition.Id, StringComparer.Ordinal);
        var seed = PermissionCatalog.RolePermissions
            .SelectMany(pair => pair.Value.Select(code => new RolePermission
            {
                RoleId = roleIds[pair.Key],
                PermissionId = permissionIds[code],
            }))
            .OrderBy(mapping => mapping.RoleId)
            .ThenBy(mapping => mapping.PermissionId)
            .ToArray();
        builder.HasData(seed);
    }
}
