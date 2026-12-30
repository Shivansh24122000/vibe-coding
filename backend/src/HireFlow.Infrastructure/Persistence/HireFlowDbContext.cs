using HireFlow.Domain.Candidates;
using HireFlow.Domain.Common;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Authorization;
using HireFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HireFlow.Infrastructure.Persistence;

public sealed class HireFlowDbContext : IdentityDbContext<HireFlowUser, IdentityRole<Guid>, Guid>
{
    private readonly TimeProvider _timeProvider;

    public HireFlowDbContext(DbContextOptions<HireFlowDbContext> options, TimeProvider? timeProvider = null)
        : base(options)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<HiringRequisition> HiringRequisitions => Set<HiringRequisition>();

    public DbSet<RequisitionSkill> RequisitionSkills => Set<RequisitionSkill>();

    public DbSet<RequisitionApproval> RequisitionApprovals => Set<RequisitionApproval>();

    public DbSet<JobOpening> JobOpenings => Set<JobOpening>();

    public DbSet<JobSkill> JobSkills => Set<JobSkill>();

    public DbSet<JobRecruiter> JobRecruiters => Set<JobRecruiter>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // DatabaseDesign §1: all UTC timestamps are datetime2(7), amounts are decimal(19,4).
        configurationBuilder.Properties<DateTime>().HaveColumnType("datetime2(7)");
        configurationBuilder.Properties<decimal>().HavePrecision(19, 4);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HireFlowDbContext).Assembly);
        modelBuilder.Entity<HireFlowUser>().HasIndex(user => user.NormalizedEmail).IsUnique();
        modelBuilder.Entity<HireFlowUser>().Property(user => user.RowVersion).IsRowVersion();
        modelBuilder.Entity<IdentityRole<Guid>>().HasData(RoleSeedData.Roles);
        modelBuilder.Entity<CandidateProfile>(profile =>
        {
            profile.ToTable("CandidateProfiles");
            profile.HasKey(candidate => candidate.CandidateId);
            profile.Property(candidate => candidate.FullName).HasMaxLength(150);
            profile.HasOne<HireFlowUser>().WithOne().HasForeignKey<CandidateProfile>(candidate => candidate.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            profile.HasOne<HireFlowUser>().WithMany().HasForeignKey(candidate => candidate.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            profile.HasOne<HireFlowUser>().WithMany().HasForeignKey(candidate => candidate.UpdatedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(AuditableEntity).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property(nameof(AuditableEntity.RowVersion))
                    .IsRowVersion()
                    .IsConcurrencyToken();
            }

            foreach (var property in entityType.GetProperties())
            {
                // DatabaseDesign §1: currency codes are char(3), non-unicode fixed length.
                if (string.Equals(property.Name, "Currency", StringComparison.Ordinal))
                {
                    property.SetColumnType("char(3)");
                    property.SetMaxLength(3);
                    property.SetIsFixedLength(true);
                    property.SetIsUnicode(false);
                }
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAuditLogsAreAppendOnly();
        StampAuditableEntities();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAuditLogsAreAppendOnly();
        StampAuditableEntities();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void GuardAuditLogsAreAppendOnly()
    {
        var forbidden = ChangeTracker.Entries<AuditLog>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (forbidden)
        {
            throw new InvalidOperationException("Audit logs are append-only and cannot be modified or deleted.");
        }
    }

    private void StampAuditableEntities()
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.CreatedAtUtc == default)
                {
                    entry.Entity.CreatedAtUtc = now;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = now;
            }
        }
    }
}
