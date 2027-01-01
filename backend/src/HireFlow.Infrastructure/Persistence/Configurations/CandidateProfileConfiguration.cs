using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class CandidateProfileConfiguration :
    IEntityTypeConfiguration<CandidateProfile>,
    IEntityTypeConfiguration<CandidateEducation>,
    IEntityTypeConfiguration<CandidateExperience>,
    IEntityTypeConfiguration<CandidateSkill>,
    IEntityTypeConfiguration<CandidateDocument>
{
    public void Configure(EntityTypeBuilder<CandidateProfile> profile)
    {
        profile.ToTable("CandidateProfiles", table =>
        {
            table.HasCheckConstraint("CK_CandidateProfiles_ExperienceMonths", "[ExperienceMonths] BETWEEN 0 AND 720");
            table.HasCheckConstraint("CK_CandidateProfiles_NoticeDays", "[NoticeDays] IS NULL OR [NoticeDays] BETWEEN 0 AND 365");
            table.HasCheckConstraint("CK_CandidateProfiles_SalaryCurrency",
                "([ExpectedSalary] IS NULL AND [Currency] IS NULL) OR ([ExpectedSalary] IS NOT NULL AND [ExpectedSalary] >= 0 AND [Currency] IS NOT NULL)");
        });
        profile.HasKey(candidate => candidate.CandidateId);
        profile.Property(candidate => candidate.FullName).HasMaxLength(150);
        profile.Property(candidate => candidate.Phone).HasMaxLength(40);
        profile.Property(candidate => candidate.Location).HasMaxLength(150);
        profile.Property(candidate => candidate.CurrentDesignation).HasMaxLength(150);
        profile.Property(candidate => candidate.PortfolioUrl).HasMaxLength(500);
        profile.Property(candidate => candidate.LinkedInUrl).HasMaxLength(500);
        profile.HasOne<HireFlowUser>().WithOne().HasForeignKey<CandidateProfile>(candidate => candidate.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        OrganizationConfiguration.ConfigureAuditActors(profile);

        profile.HasMany(candidate => candidate.Education).WithOne().HasForeignKey(item => item.CandidateId);
        profile.HasMany(candidate => candidate.Experience).WithOne().HasForeignKey(item => item.CandidateId);
        profile.HasMany(candidate => candidate.Skills).WithOne().HasForeignKey(item => item.CandidateId);
        profile.HasMany(candidate => candidate.Documents).WithOne(document => document.Candidate)
            .HasForeignKey(document => document.CandidateId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<CandidateEducation> education)
    {
        education.ToTable("CandidateEducation", table =>
            table.HasCheckConstraint("CK_CandidateEducation_PassingYear", "[PassingYear] BETWEEN 1950 AND 9999"));
        education.HasKey(item => item.EducationId);
        education.Property(item => item.Degree).HasMaxLength(150);
        education.Property(item => item.Institution).HasMaxLength(150);
        OrganizationConfiguration.ConfigureAuditActors(education);
    }

    public void Configure(EntityTypeBuilder<CandidateExperience> experience)
    {
        experience.ToTable("CandidateExperience", table =>
            table.HasCheckConstraint("CK_CandidateExperience_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]"));
        experience.HasKey(item => item.ExperienceId);
        experience.Property(item => item.Company).HasMaxLength(150);
        experience.Property(item => item.Designation).HasMaxLength(150);
        OrganizationConfiguration.ConfigureAuditActors(experience);
    }

    public void Configure(EntityTypeBuilder<CandidateSkill> skill)
    {
        skill.ToTable("CandidateSkills");
        skill.HasKey(item => new { item.CandidateId, item.SkillId });
        skill.HasOne<Skill>().WithMany().HasForeignKey(item => item.SkillId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CandidateDocument> document)
    {
        document.ToTable("CandidateDocuments", table =>
        {
            table.HasCheckConstraint("CK_CandidateDocuments_VersionNo_Positive", "[VersionNo] > 0");
            table.HasCheckConstraint("CK_CandidateDocuments_ByteSize", "[ByteSize] > 0 AND [ByteSize] <= 5242880");
            table.HasCheckConstraint("CK_CandidateDocuments_ContentType", "[ContentType] = 'application/pdf'");
            table.HasCheckConstraint(
                "CK_CandidateDocuments_ScanStatus",
                "[ScanStatus] IN ('Quarantined', 'Ready', 'Rejected')");
            table.HasCheckConstraint(
                "CK_CandidateDocuments_OriginalName_NotBlank",
                "LEN(LTRIM(RTRIM([OriginalName]))) > 0");
            table.HasCheckConstraint(
                "CK_CandidateDocuments_ObjectKey_NotBlank",
                "LEN(LTRIM(RTRIM([ObjectKey]))) > 0");
        });
        document.HasKey(item => item.DocumentId);
        document.HasAlternateKey(item => new { item.CandidateId, item.DocumentId });
        document.Property(item => item.ObjectKey).HasMaxLength(64).IsUnicode(false);
        document.Property(item => item.OriginalName).HasMaxLength(255);
        document.Property(item => item.ContentType).HasMaxLength(100).IsUnicode(false);
        document.Property(item => item.ScanStatus).HasMaxLength(20).IsUnicode(false);
        document.Property(item => item.Sha256).HasColumnType("binary(32)").HasMaxLength(32).IsFixedLength();
        document.Property(item => item.UploadedAtUtc).HasColumnType("datetime2(7)");
        document.HasIndex(item => item.ObjectKey).IsUnique();
        document.HasIndex(item => new { item.CandidateId, item.VersionNo }).IsUnique();
        // The alternate key (CandidateId, DocumentId) is the principal key Week 8's composite
        // application-to-resume foreign key will reference.
        OrganizationConfiguration.ConfigureAuditActors(document);
    }
}
