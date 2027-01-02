using HireFlow.Domain.Applications;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Jobs;
using HireFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationConfiguration :
    IEntityTypeConfiguration<JobApplication>,
    IEntityTypeConfiguration<ApplicationStatusHistory>,
    IEntityTypeConfiguration<ApplicationNote>
{
    public void Configure(EntityTypeBuilder<JobApplication> builder)
    {
        builder.ToTable("JobApplications", table =>
        {
            table.HasCheckConstraint(
                "CK_JobApplications_ApplicationNo_NotBlank",
                "LEN(LTRIM(RTRIM([ApplicationNo]))) > 0");
            table.HasCheckConstraint(
                "CK_JobApplications_Source_NotBlank",
                "LEN(LTRIM(RTRIM([Source]))) > 0");
            table.HasCheckConstraint(
                "CK_JobApplications_Status",
                "[Status] IN ('Applied', 'Screening', 'Shortlisted', 'Interviewing', 'Selected', " +
                "'Offered', 'OfferAccepted', 'Joined', 'NotJoined', 'Rejected', 'Withdrawn')");
            table.HasCheckConstraint(
                "CK_JobApplications_ProfileSnapshotJson",
                "ISJSON([ProfileSnapshotJson]) = 1");
            table.HasCheckConstraint(
                "CK_JobApplications_JobRequirementsSnapshotJson",
                "ISJSON([JobRequirementsSnapshotJson]) = 1");
        });

        builder.HasKey(application => application.ApplicationId);
        builder.Property(application => application.ApplicationNo).HasMaxLength(40).IsUnicode(false);
        builder.Property(application => application.Source).HasMaxLength(30).IsUnicode(false);
        builder.Property(application => application.Status).HasMaxLength(30).IsUnicode(false);
        builder.Property(application => application.ProfileSnapshotJson).IsRequired();
        builder.Property(application => application.JobRequirementsSnapshotJson).IsRequired();
        builder.Property(application => application.AppliedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(application => application.SelectedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(application => application.JoinedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(application => application.ActualJoiningDate).HasColumnType("date");

        builder.HasIndex(application => application.ApplicationNo).IsUnique();
        builder.HasIndex(application => new { application.JobId, application.CandidateId })
            .IsUnique()
            .HasDatabaseName("UQ_JobApplications_JobCandidate");
        builder.HasIndex(application => new
            {
                application.JobId,
                application.Status,
                application.AppliedAtUtc,
                application.ApplicationId,
            })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("IX_Applications_Job_Status_Applied");
        builder.HasIndex(application => new
            {
                application.CandidateId,
                application.AppliedAtUtc,
                application.ApplicationId,
            })
            .IsDescending(false, true, true)
            .HasDatabaseName("IX_Applications_Candidate_Applied");

        builder.HasOne<JobOpening>().WithMany().HasForeignKey(application => application.JobId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CandidateProfile>().WithMany().HasForeignKey(application => application.CandidateId)
            .OnDelete(DeleteBehavior.Restrict);
        // Composite FK ensures the resume version belongs to the applying candidate.
        builder.HasOne<CandidateDocument>().WithMany()
            .HasForeignKey(application => new { application.CandidateId, application.ResumeDocumentId })
            .HasPrincipalKey(document => new { document.CandidateId, document.DocumentId })
            .OnDelete(DeleteBehavior.Restrict);
        OrganizationConfiguration.ConfigureAuditActors(builder);
    }

    public void Configure(EntityTypeBuilder<ApplicationStatusHistory> builder)
    {
        builder.ToTable("ApplicationStatusHistory", table =>
        {
            table.HasCheckConstraint(
                "CK_ApplicationStatusHistory_ToStatus",
                "[ToStatus] IN ('Applied', 'Screening', 'Shortlisted', 'Interviewing', 'Selected', " +
                "'Offered', 'OfferAccepted', 'Joined', 'NotJoined', 'Rejected', 'Withdrawn')");
            table.HasCheckConstraint(
                "CK_ApplicationStatusHistory_FromStatus",
                "[FromStatus] IS NULL OR [FromStatus] IN ('Applied', 'Screening', 'Shortlisted', " +
                "'Interviewing', 'Selected', 'Offered', 'OfferAccepted', 'Joined', 'NotJoined', " +
                "'Rejected', 'Withdrawn')");
        });

        builder.HasKey(history => history.HistoryId);
        builder.Property(history => history.FromStatus).HasMaxLength(30).IsUnicode(false);
        builder.Property(history => history.ToStatus).HasMaxLength(30).IsUnicode(false).IsRequired();
        builder.Property(history => history.Reason).HasMaxLength(1000);
        builder.Property(history => history.OccurredAtUtc).HasColumnType("datetime2(7)");
        builder.HasOne<JobApplication>().WithMany().HasForeignKey(history => history.ApplicationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<HireFlowUser>().WithMany().HasForeignKey(history => history.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(history => new { history.ApplicationId, history.OccurredAtUtc, history.HistoryId })
            .HasDatabaseName("IX_ApplicationStatusHistory_Application");
    }

    public void Configure(EntityTypeBuilder<ApplicationNote> builder)
    {
        builder.ToTable("ApplicationNotes", table =>
            table.HasCheckConstraint("CK_ApplicationNotes_Body_NotBlank",
                "LEN(LTRIM(RTRIM([Body]))) > 0"));

        builder.HasKey(note => note.NoteId);
        builder.Property(note => note.Body).HasMaxLength(4000).IsRequired();
        builder.Property(note => note.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.HasOne<JobApplication>().WithMany().HasForeignKey(note => note.ApplicationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<HireFlowUser>().WithMany().HasForeignKey(note => note.AuthorUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(note => new { note.ApplicationId, note.CreatedAtUtc, note.NoteId })
            .HasDatabaseName("IX_ApplicationNotes_Application");
    }
}
