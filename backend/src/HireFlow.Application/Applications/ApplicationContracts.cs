using HireFlow.Application.Admin;
using HireFlow.Application.Jobs;

namespace HireFlow.Application.Applications;

/// <summary>
/// Actor facts for application commands. Permissions come from the validated access token; the
/// candidate profile, recruiter assignment and department scope are always resolved server-side.
/// </summary>
public sealed record ApplicationActor(Guid UserId, IReadOnlySet<string> Permissions);

public sealed record ApplyCommand(long ResumeDocumentId, string? Source);

/// <summary>Response returned when a candidate applies (APIReference section 4).</summary>
public sealed record ApplicationCreated(
    long ApplicationId,
    string ApplicationNo,
    long JobId,
    string Status,
    DateTime AppliedAtUtc);

public sealed record ApplicationQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction,
    string? Status,
    long? JobId,
    string? Search);

public sealed record CandidateApplicationQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction);

public sealed record ApplicationSummary(
    long ApplicationId,
    string ApplicationNo,
    long JobId,
    string JobNo,
    string JobTitle,
    long CandidateId,
    string CandidateName,
    string Status,
    DateTime AppliedAtUtc,
    DateTime? UpdatedAtUtc);

public sealed record CandidateApplicationSummary(
    long ApplicationId,
    string ApplicationNo,
    long JobId,
    string JobTitle,
    string JobSlug,
    string Status,
    DateTime AppliedAtUtc,
    bool CanWithdraw);

public sealed record ApplicationResumeView(
    long DocumentId,
    int VersionNo,
    string OriginalName,
    long ByteSize,
    string ScanStatus,
    DateTime UploadedAtUtc);

public sealed record ApplicationStaffActions(
    bool CanScreen,
    bool CanShortlist,
    bool CanReject,
    bool CanSelect,
    bool CanAddNote);

public sealed record CandidateApplicationActions(bool CanWithdraw);

public sealed record InternalApplicationDetail(
    long ApplicationId,
    string ApplicationNo,
    long JobId,
    string JobNo,
    string JobTitle,
    string JobSlug,
    string JobStatus,
    DateTime DeadlineUtc,
    long CandidateId,
    string CandidateName,
    string Status,
    string Source,
    DateTime AppliedAtUtc,
    DateTime? SelectedAtUtc,
    DateTime? UpdatedAtUtc,
    ApplicationResumeView Resume,
    ApplicationProfileSnapshot ProfileSnapshot,
    JobRequirementsSnapshot JobRequirements,
    ApplicationStaffActions Actions);

/// <summary>
/// Public-safe candidate projection. Internal workflow states are mapped to BR-03 candidate-visible
/// statuses; internal notes, evaluations and confidential rejection reasons are never included.
/// </summary>
public sealed record CandidateApplicationDetail(
    long ApplicationId,
    string ApplicationNo,
    long JobId,
    string JobTitle,
    string JobSlug,
    string Status,
    DateTime AppliedAtUtc,
    DateTime? UpdatedAtUtc,
    ApplicationResumeView Resume,
    CandidateApplicationActions Actions);

public sealed record ApplicationDetailResult(object Detail, byte[] RowVersion);

public sealed record ApplicationHistoryEntry(
    long HistoryId,
    string? FromStatus,
    string ToStatus,
    Guid? ActorUserId,
    string? Reason,
    DateTime OccurredAtUtc);

/// <summary>
/// Candidate-safe history projection: candidate-visible statuses only, with no internal history
/// ids, actor ids or confidential reasons.
/// </summary>
public sealed record CandidateApplicationHistoryEntry(
    string? FromStatus,
    string ToStatus,
    DateTime OccurredAtUtc);

public sealed record ApplicationHistoryResult(
    bool CandidateSafe,
    IReadOnlyList<ApplicationHistoryEntry> Internal,
    IReadOnlyList<CandidateApplicationHistoryEntry> Candidate);

public sealed record ApplicationNoteView(
    long NoteId,
    long ApplicationId,
    Guid AuthorUserId,
    string AuthorName,
    string Body,
    DateTime CreatedAtUtc);

public interface IApplicationService
{
    Task<ApplicationCreated> ApplyAsync(
        long jobId,
        ApplyCommand command,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ApplicationSummary>> ListAsync(
        ApplicationQuery query,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<PagedResult<CandidateApplicationSummary>> ListMineAsync(
        CandidateApplicationQuery query,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> GetAsync(
        long applicationId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> ScreenAsync(
        long applicationId,
        byte[] expectedVersion,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> ShortlistAsync(
        long applicationId,
        string? reason,
        byte[] expectedVersion,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> RejectAsync(
        long applicationId,
        string reason,
        byte[] expectedVersion,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> SelectAsync(
        long applicationId,
        string reason,
        byte[] expectedVersion,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<ApplicationDetailResult> WithdrawAsync(
        long applicationId,
        string? reason,
        byte[] expectedVersion,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<ApplicationNoteView> AddNoteAsync(
        long applicationId,
        string body,
        ApplicationActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApplicationNoteView>> ListNotesAsync(
        long applicationId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<ApplicationHistoryResult> GetHistoryAsync(
        long applicationId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);
}
