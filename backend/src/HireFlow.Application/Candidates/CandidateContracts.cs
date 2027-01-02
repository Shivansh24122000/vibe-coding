namespace HireFlow.Application.Candidates;

public sealed record CandidateEducationInput(string Degree, string Institution, int PassingYear);

public sealed record CandidateExperienceInput(
    string Company,
    string Designation,
    DateOnly StartDate,
    DateOnly? EndDate);

public sealed record CandidateProfileContent(
    string FullName,
    string? Phone,
    string? Location,
    string? CurrentDesignation,
    int ExperienceMonths,
    decimal? ExpectedSalary,
    string? Currency,
    int? NoticeDays,
    string? PortfolioUrl,
    string? LinkedInUrl,
    IReadOnlyList<CandidateEducationInput> Education,
    IReadOnlyList<CandidateExperienceInput> Experience,
    IReadOnlyList<long> SkillIds);

public sealed record CandidateEducationView(long EducationId, string Degree, string Institution, int PassingYear);

public sealed record CandidateExperienceView(
    long ExperienceId,
    string Company,
    string Designation,
    DateOnly StartDate,
    DateOnly? EndDate);

public sealed record CandidateSkillView(long SkillId, string Name);

public sealed record CandidateProfileView(
    long CandidateId,
    string FullName,
    string? Phone,
    string? Location,
    string? CurrentDesignation,
    int ExperienceMonths,
    decimal? ExpectedSalary,
    string? Currency,
    int? NoticeDays,
    string? PortfolioUrl,
    string? LinkedInUrl,
    IReadOnlyList<CandidateEducationView> Education,
    IReadOnlyList<CandidateExperienceView> Experience,
    IReadOnlyList<CandidateSkillView> Skills,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);

public sealed record CandidateProfileResult(CandidateProfileView Profile, byte[] RowVersion);

public sealed record CandidateDocumentView(
    long DocumentId,
    int VersionNo,
    string OriginalName,
    string ContentType,
    long ByteSize,
    string Sha256,
    string ScanStatus,
    DateTime UploadedAtUtc);

public sealed record CandidateDocumentDownload(
    string OriginalName,
    string ContentType,
    Stream Content);

public sealed record CandidateDocumentUpload(
    Stream Content,
    string? OriginalName,
    string? ContentType);

public interface ICandidateProfileService
{
    Task<CandidateProfileResult> GetProfileAsync(Guid actorUserId, CancellationToken cancellationToken = default);

    Task<CandidateProfileResult> UpdateProfileAsync(
        CandidateProfileContent content,
        byte[] expectedVersion,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);

}

public interface ICandidateService : ICandidateProfileService
{
    Task<IReadOnlyList<CandidateDocumentView>> ListDocumentsAsync(
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<CandidateDocumentView> UploadDocumentAsync(
        CandidateDocumentUpload upload,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<CandidateDocumentDownload> DownloadDocumentAsync(
        long documentId,
        Guid actorUserId,
        IReadOnlySet<string> permissions,
        string traceId,
        CancellationToken cancellationToken = default);
}
