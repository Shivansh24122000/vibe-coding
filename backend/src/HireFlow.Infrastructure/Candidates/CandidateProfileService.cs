using System.Data;
using System.Security.Cryptography;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Candidates;

/// <summary>
/// Implements candidate self-service profile and resume management (FR-06/FR-07, BR-03 prerequisite).
/// Ownership is always derived from the authenticated user; documents are private objects in
/// <see cref="IFileStorage"/> and only Ready versions can be downloaded with an attachment response.
/// </summary>
internal sealed class CandidateProfileService(
    HireFlowDbContext database,
    IAuditLogWriter audit,
    IFileStorage storage,
    IFileScanner scanner,
    TimeProvider clock) : ICandidateService
{
    private const string ProfileObjectType = "CandidateProfile";
    private const string DocumentObjectType = "CandidateDocument";

    public async Task<CandidateProfileResult> GetProfileAsync(Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var profile = await database.Set<CandidateProfile>().AsNoTracking().AsSingleQuery()
            .Where(candidate => candidate.UserId == actorUserId)
            .Select(candidate => new CandidateProfileResult(
                new CandidateProfileView(candidate.CandidateId, candidate.FullName, candidate.Phone, candidate.Location,
                    candidate.CurrentDesignation, candidate.ExperienceMonths, candidate.ExpectedSalary, candidate.Currency,
                    candidate.NoticeDays, candidate.PortfolioUrl, candidate.LinkedInUrl,
                    candidate.Education.OrderBy(item => item.EducationId)
                        .Select(item => new CandidateEducationView(item.EducationId, item.Degree, item.Institution, item.PassingYear)).ToArray(),
                    candidate.Experience.OrderBy(item => item.ExperienceId)
                        .Select(item => new CandidateExperienceView(item.ExperienceId, item.Company, item.Designation, item.StartDate, item.EndDate)).ToArray(),
                    (from link in candidate.Skills
                     join skill in database.Set<Skill>() on link.SkillId equals skill.SkillId
                     orderby skill.Name, skill.SkillId
                     select new CandidateSkillView(skill.SkillId, skill.Name)).ToArray(),
                    candidate.CreatedAtUtc, candidate.UpdatedAtUtc), candidate.RowVersion))
            .SingleOrDefaultAsync(cancellationToken);
        return profile ?? throw MissingProfile();
    }

    public async Task<CandidateProfileResult> UpdateProfileAsync(CandidateProfileContent content, byte[] expectedVersion,
        Guid actorUserId, string traceId, CancellationToken cancellationToken = default)
    {
        var normalized = CandidateProfileRules.NormalizeAndValidate(content, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        var profile = await database.Set<CandidateProfile>()
            .FromSqlInterpolated($"SELECT * FROM dbo.CandidateProfiles WITH (UPDLOCK) WHERE UserId = {actorUserId}")
            .SingleOrDefaultAsync(cancellationToken) ?? throw MissingProfile();
        if (!profile.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            throw new PreconditionFailedAppException();
        }

        await database.Entry(profile).Collection(candidate => candidate.Education).LoadAsync(cancellationToken);
        await database.Entry(profile).Collection(candidate => candidate.Experience).LoadAsync(cancellationToken);
        await database.Entry(profile).Collection(candidate => candidate.Skills).LoadAsync(cancellationToken);
        var existingIds = profile.Skills.Select(item => item.SkillId).ToHashSet();
        var addedIds = normalized.SkillIds.Except(existingIds).ToArray();
        if (addedIds.Length > 0 && await database.Set<Skill>()
            .CountAsync(item => addedIds.Contains(item.SkillId) && item.IsActive, cancellationToken) != addedIds.Length)
        {
            throw new ValidationAppException(errors: new Dictionary<string, string[]>
                { ["skillIds"] = ["Newly selected skills must exist and be active."] }, code: CandidateProfileRules.ValidationCode);
        }

        profile.FullName = normalized.FullName;
        profile.Phone = normalized.Phone;
        profile.Location = normalized.Location;
        profile.CurrentDesignation = normalized.CurrentDesignation;
        profile.ExperienceMonths = normalized.ExperienceMonths;
        profile.ExpectedSalary = normalized.ExpectedSalary;
        profile.Currency = normalized.Currency;
        profile.NoticeDays = normalized.NoticeDays;
        profile.PortfolioUrl = normalized.PortfolioUrl;
        profile.LinkedInUrl = normalized.LinkedInUrl;
        profile.UpdatedBy = actorUserId;
        database.Entry(profile).Property(candidate => candidate.UpdatedBy).IsModified = true;

        database.RemoveRange(profile.Education);
        database.RemoveRange(profile.Experience);
        database.RemoveRange(profile.Skills.Where(item => !normalized.SkillIds.Contains(item.SkillId)).ToArray());
        database.AddRange(normalized.Education.Select(item => new CandidateEducation
        {
            CandidateId = profile.CandidateId, Degree = item.Degree, Institution = item.Institution,
            PassingYear = item.PassingYear, CreatedBy = actorUserId,
        }));
        database.AddRange(normalized.Experience.Select(item => new CandidateExperience
        {
            CandidateId = profile.CandidateId, Company = item.Company, Designation = item.Designation,
            StartDate = item.StartDate, EndDate = item.EndDate, CreatedBy = actorUserId,
        }));
        database.AddRange(addedIds.Select(id => new CandidateSkill { CandidateId = profile.CandidateId, SkillId = id }));
        await audit.WriteAsync(new AuditLogEntry(actorUserId, ProfileObjectType, profile.CandidateId.ToString(),
            "CandidateProfileUpdated", null, null, null, traceId), cancellationToken);

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException();
        }

        var result = await GetProfileAsync(actorUserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<CandidateDocumentView>> ListDocumentsAsync(
        Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var candidateId = await ResolveCandidateIdAsync(actorUserId, cancellationToken);
        var rows = await database.CandidateDocuments.AsNoTracking()
            .Where(document => document.CandidateId == candidateId)
            .OrderByDescending(document => document.VersionNo)
            .ThenByDescending(document => document.DocumentId)
            .Select(document => new DocumentRow(
                document.DocumentId,
                document.VersionNo,
                document.OriginalName,
                document.ContentType,
                document.ByteSize,
                document.Sha256,
                document.ScanStatus,
                document.UploadedAtUtc))
            .ToArrayAsync(cancellationToken);
        return rows.Select(ToView).ToArray();
    }

    public async Task<CandidateDocumentView> UploadDocumentAsync(
        CandidateDocumentUpload upload, Guid actorUserId, string traceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (!CandidateProfileRules.IsPdfContentType(upload.ContentType))
        {
            throw new UnsupportedMediaTypeAppException("Only PDF resumes are accepted.", "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        var bytes = await ReadBoundedAsync(upload.Content, CandidateProfileRules.MaxDocumentBytes, cancellationToken);
        if (!CandidateProfileRules.HasPdfSignature(bytes))
        {
            throw new UnsupportedMediaTypeAppException(
                "The uploaded file does not have a valid PDF signature.", "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        var candidateId = await ResolveCandidateIdAsync(actorUserId, cancellationToken);
        var originalName = CandidateProfileRules.SanitizeFileName(upload.OriginalName);
        var sha256 = SHA256.HashData(bytes);
        var objectKey = await storage.SaveAsync(new MemoryStream(bytes, writable: false), cancellationToken);
        var committed = false;
        var deleteAfterCommit = false;
        CandidateDocument? savedDocument = null;

        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await using var transaction = await database.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);
                try
                {
                    // Lock the candidate row so version numbers are allocated sequentially even
                    // under concurrent uploads; the unique index on (CandidateId, VersionNo) is
                    // the final guard.
                    _ = await database.Set<CandidateProfile>()
                        .FromSqlInterpolated($"SELECT * FROM dbo.CandidateProfiles WITH (UPDLOCK, HOLDLOCK) WHERE CandidateId = {candidateId}")
                        .SingleOrDefaultAsync(cancellationToken) ?? throw MissingProfile();
                    var maxVersion = await database.CandidateDocuments
                        .Where(document => document.CandidateId == candidateId)
                        .MaxAsync(document => (int?)document.VersionNo, cancellationToken) ?? 0;
                    var now = clock.GetUtcNow().UtcDateTime;
                    var document = new CandidateDocument
                    {
                        CandidateId = candidateId,
                        VersionNo = maxVersion + 1,
                        ObjectKey = objectKey,
                        OriginalName = originalName,
                        ContentType = "application/pdf",
                        ByteSize = bytes.LongLength,
                        Sha256 = sha256,
                        ScanStatus = CandidateDocumentScanStatuses.Quarantined,
                        UploadedAtUtc = now,
                        CreatedBy = actorUserId,
                    };
                    database.CandidateDocuments.Add(document);
                    await database.SaveChangesAsync(cancellationToken);
                    await audit.WriteAsync(new AuditLogEntry(actorUserId, DocumentObjectType,
                        document.DocumentId.ToString(), "CandidateDocumentUploaded", null,
                        CandidateDocumentScanStatuses.Quarantined, null, traceId), cancellationToken);

                    var verdict = await ScanSafelyAsync(bytes, cancellationToken);
                    deleteAfterCommit = false;
                    if (verdict == FileScanVerdict.Clean)
                    {
                        document.ScanStatus = CandidateDocumentScanStatuses.Ready;
                        document.UpdatedBy = actorUserId;
                        await audit.WriteAsync(new AuditLogEntry(actorUserId, DocumentObjectType,
                            document.DocumentId.ToString(), "CandidateDocumentReady",
                            CandidateDocumentScanStatuses.Quarantined, CandidateDocumentScanStatuses.Ready, null,
                            traceId), cancellationToken);
                    }
                    else if (verdict == FileScanVerdict.Infected)
                    {
                        document.ScanStatus = CandidateDocumentScanStatuses.Rejected;
                        document.UpdatedBy = actorUserId;
                        deleteAfterCommit = true;
                        await audit.WriteAsync(new AuditLogEntry(actorUserId, DocumentObjectType,
                            document.DocumentId.ToString(), "CandidateDocumentRejected",
                            CandidateDocumentScanStatuses.Quarantined, CandidateDocumentScanStatuses.Rejected, null,
                            traceId), cancellationToken);
                    }
                    else
                    {
                        // Scanner unavailable: leave the row Quarantined (not downloadable) and
                        // record the fail-closed outcome.
                        await audit.WriteAsync(new AuditLogEntry(actorUserId, DocumentObjectType,
                            document.DocumentId.ToString(), "CandidateDocumentScanUnavailable",
                            CandidateDocumentScanStatuses.Quarantined, CandidateDocumentScanStatuses.Quarantined,
                            "SCANNER_UNAVAILABLE", traceId), cancellationToken);
                    }

                    await database.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                    savedDocument = document;
                    break;
                }
                catch (DbUpdateException exception) when (
                    exception.InnerException is SqlException { Number: 2601 or 2627 } && attempt < 2)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    database.ChangeTracker.Clear();
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            }
        }
        catch
        {
            if (!committed)
            {
                await TryDeleteOrphanAsync(objectKey);
            }

            throw;
        }

        if (deleteAfterCommit)
        {
            await TryDeleteOrphanAsync(objectKey);
        }

        return ToView(savedDocument!);
    }

    public async Task<CandidateDocumentDownload> DownloadDocumentAsync(
        long documentId, Guid actorUserId, IReadOnlySet<string> permissions, string traceId,
        CancellationToken cancellationToken = default)
    {
        var record = await database.CandidateDocuments.AsNoTracking()
            .Where(item => item.DocumentId == documentId)
            .Select(item => new { item.CandidateId, item.ObjectKey, item.OriginalName, item.ScanStatus })
            .SingleOrDefaultAsync(cancellationToken);
        if (record is null)
        {
            throw DocumentMissing();
        }

        var isOwner = await database.Set<CandidateProfile>().AsNoTracking()
            .AnyAsync(profile => profile.CandidateId == record.CandidateId && profile.UserId == actorUserId,
                cancellationToken);
        if (!isOwner && !await CanReadAssignedApplicationDocumentAsync(
                record.CandidateId, documentId, actorUserId, permissions, cancellationToken))
        {
            // Concealed 404 for unrelated candidates and staff outside the assigned application scope.
            throw DocumentMissing();
        }

        var document = new { record.ObjectKey, record.OriginalName, record.ScanStatus };
        if (document.ScanStatus != CandidateDocumentScanStatuses.Ready)
        {
            throw new NotFoundAppException("Document is not ready for download.", "DOCUMENT_NOT_READY");
        }

        Stream content;
        try
        {
            content = await storage.OpenReadAsync(document.ObjectKey, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            throw DocumentMissing();
        }
        catch (DirectoryNotFoundException)
        {
            throw DocumentMissing();
        }

        try
        {
            await audit.WriteAsync(new AuditLogEntry(actorUserId, DocumentObjectType, documentId.ToString(),
                "CandidateDocumentDownloaded", CandidateDocumentScanStatuses.Ready,
                CandidateDocumentScanStatuses.Ready, null, traceId), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }

        return new CandidateDocumentDownload(document.OriginalName, "application/pdf", content);
    }

    /// <summary>
    /// APIReference section 4: ready resume versions are downloadable by assigned-application staff
    /// (assigned recruiter, department manager/HR scope; interviewer panel assignment arrives with
    /// Week 9) in addition to the owning candidate. Admin has no document permission at all.
    /// </summary>
    private async Task<bool> CanReadAssignedApplicationDocumentAsync(
        long candidateId, long documentId, Guid actorUserId, IReadOnlySet<string> permissions,
        CancellationToken cancellationToken)
    {
        if (!permissions.Contains(PermissionCodes.ApplicationRead)
            || !permissions.Contains(PermissionCodes.CandidateDocumentRead))
        {
            return false;
        }

        var applications = database.JobApplications.AsNoTracking()
            .Where(application => application.CandidateId == candidateId
                && application.ResumeDocumentId == documentId);
        if (permissions.Contains(PermissionCodes.RequisitionApprove))
        {
            return await applications.AnyAsync(cancellationToken);
        }

        var employee = await database.Set<EmployeeProfile>().AsNoTracking()
            .Where(item => item.UserId == actorUserId)
            .Select(item => new { item.EmployeeId, item.DepartmentId })
            .SingleOrDefaultAsync(cancellationToken);
        if (employee is null)
        {
            return false;
        }

        if (permissions.Contains(PermissionCodes.JobManage)
            && await applications.AnyAsync(application => database.JobRecruiters.Any(recruiter =>
                    recruiter.JobId == application.JobId && recruiter.EmployeeId == employee.EmployeeId),
                cancellationToken))
        {
            return true;
        }

        if (permissions.Contains(PermissionCodes.RequisitionCreate)
            && await applications.AnyAsync(application => database.JobOpenings.Any(job =>
                    job.JobId == application.JobId && database.HiringRequisitions.Any(requisition =>
                        requisition.RequisitionId == job.RequisitionId
                        && requisition.DepartmentId == employee.DepartmentId)),
                cancellationToken))
        {
            return true;
        }

        // Panel-assigned interviewer scope is added with Interviews/InterviewPanel (Week 9); until
        // then interviewers fail closed and see a concealed 404.
        return false;
    }

    private async Task<long> ResolveCandidateIdAsync(Guid actorUserId, CancellationToken cancellationToken) =>
        await database.Set<CandidateProfile>().AsNoTracking()
            .Where(profile => profile.UserId == actorUserId)
            .Select(profile => (long?)profile.CandidateId)
            .SingleOrDefaultAsync(cancellationToken) ?? throw MissingProfile();

    private async Task<FileScanVerdict> ScanSafelyAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        try
        {
            await using var scanStream = new MemoryStream(bytes, writable: false);
            return await scanner.ScanAsync(scanStream, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return FileScanVerdict.Unavailable;
        }
    }

    private async Task TryDeleteOrphanAsync(string objectKey)
    {
        try
        {
            await storage.DeleteIfExistsAsync(objectKey, CancellationToken.None);
        }
        catch
        {
            // Best effort cleanup; an undeleted object is unreachable because it has no database
            // row (or is marked Rejected) and is never downloadable.
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream content, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await content.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maxBytes)
            {
                throw new PayloadTooLargeAppException(
                    "The resume must be 5 MB or smaller.", "CANDIDATE_DOCUMENT_TOO_LARGE");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static CandidateDocumentView ToView(DocumentRow row) =>
        new(row.DocumentId, row.VersionNo, row.OriginalName, row.ContentType, row.ByteSize,
            Convert.ToHexString(row.Sha256).ToLowerInvariant(), row.ScanStatus, row.UploadedAtUtc);

    private static CandidateDocumentView ToView(CandidateDocument document) =>
        new(document.DocumentId, document.VersionNo, document.OriginalName, document.ContentType,
            document.ByteSize, Convert.ToHexString(document.Sha256).ToLowerInvariant(), document.ScanStatus,
            document.UploadedAtUtc);

    private static NotFoundAppException MissingProfile() =>
        new("Candidate profile was not found.", "CANDIDATE_PROFILE_NOT_FOUND");

    private static NotFoundAppException DocumentMissing() =>
        new("Document was not found.", "DOCUMENT_NOT_FOUND");

    private sealed record DocumentRow(
        long DocumentId,
        int VersionNo,
        string OriginalName,
        string ContentType,
        long ByteSize,
        byte[] Sha256,
        string ScanStatus,
        DateTime UploadedAtUtc);
}
