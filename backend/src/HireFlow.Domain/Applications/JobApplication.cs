using HireFlow.Domain.Common;

namespace HireFlow.Domain.Applications;

/// <summary>Canonical internal application status strings from BusinessRules BR-03.</summary>
public static class ApplicationStatuses
{
    public const string Applied = "Applied";
    public const string Screening = "Screening";
    public const string Shortlisted = "Shortlisted";
    public const string Interviewing = "Interviewing";
    public const string Selected = "Selected";
    public const string Offered = "Offered";
    public const string OfferAccepted = "OfferAccepted";
    public const string Joined = "Joined";
    public const string NotJoined = "NotJoined";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";

    public static IReadOnlyList<string> All { get; } =
    [
        Applied, Screening, Shortlisted, Interviewing, Selected, Offered, OfferAccepted,
        Joined, NotJoined, Rejected, Withdrawn,
    ];

    /// <summary>Rejected, Withdrawn, Joined and NotJoined are terminal in MVP.</summary>
    public static bool IsTerminal(string status) => status is Rejected or Withdrawn or Joined or NotJoined;

    /// <summary>
    /// Statuses that still commit the job for BR-02 cancellation checks. Rejected, Withdrawn and
    /// NotJoined applications no longer block cancellation; a Joined hire still does.
    /// </summary>
    public static bool IsLiveCommitment(string status) => status is not (Rejected or Withdrawn or NotJoined);

    /// <summary>States from which an owning candidate may withdraw (blocked once an offer is accepted).</summary>
    public static bool CanWithdraw(string status) =>
        status is Applied or Screening or Shortlisted or Interviewing or Selected or Offered;

    /// <summary>Public-safe candidate-visible mapping; never exposes internal workflow detail.</summary>
    public static string ToCandidateStatus(string status) => status switch
    {
        Applied => "Submitted",
        Screening => "Under review",
        Shortlisted => "Shortlisted",
        Interviewing => "Interview",
        Selected => "Under consideration",
        Offered => "Offer available",
        OfferAccepted => "Offer accepted",
        Joined => "Joined",
        NotJoined => "Not joined",
        Rejected => "Not proceeding",
        Withdrawn => "Withdrawn",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown application status."),
    };
}

/// <summary>Allowlisted application source codes accepted by apply (SCREAMING-free stable strings).</summary>
public static class ApplicationSources
{
    public const string CareerPortal = "CareerPortal";
    public const string Referral = "Referral";
    public const string Campus = "Campus";
    public const string Event = "Event";
    public const string Other = "Other";

    public static IReadOnlyList<string> All { get; } = [CareerPortal, Referral, Campus, Event, Other];

    public static bool IsKnown(string source) => All.Contains(source, StringComparer.Ordinal);
}

/// <summary>
/// Job application aggregate (FR-07/FR-08, BR-03). The submission carries an immutable profile
/// snapshot, job requirements snapshot and resume document reference; every transition appends an
/// explicit history row plus audit/outbox rows in the service transaction.
/// </summary>
public sealed class JobApplication : AuditableEntity
{
    public long ApplicationId { get; set; }

    public long JobId { get; set; }

    public long CandidateId { get; set; }

    public long ResumeDocumentId { get; set; }

    public required string ApplicationNo { get; set; }

    public required string ProfileSnapshotJson { get; set; }

    public string Source { get; set; } = ApplicationSources.CareerPortal;

    public required string JobRequirementsSnapshotJson { get; set; }

    public DateTime AppliedAtUtc { get; set; }

    public string Status { get; set; } = ApplicationStatuses.Applied;

    public DateTime? SelectedAtUtc { get; set; }

    public DateTime? JoinedAtUtc { get; set; }

    public DateOnly? ActualJoiningDate { get; set; }

    public void StartScreening()
    {
        if (Status != ApplicationStatuses.Applied)
        {
            throw new ApplicationStateException(Status, "screen");
        }

        Status = ApplicationStatuses.Screening;
    }

    public void Shortlist()
    {
        if (Status != ApplicationStatuses.Screening)
        {
            throw new ApplicationStateException(Status, "shortlist");
        }

        Status = ApplicationStatuses.Shortlisted;
    }

    public void StartInterviewing()
    {
        if (Status != ApplicationStatuses.Shortlisted)
        {
            throw new ApplicationStateException(Status, "schedule interview");
        }

        Status = ApplicationStatuses.Interviewing;
    }

    public void Select(DateTime selectedAtUtc)
    {
        if (Status != ApplicationStatuses.Interviewing)
        {
            throw new ApplicationStateException(Status, "select");
        }

        Status = ApplicationStatuses.Selected;
        SelectedAtUtc = DateTime.SpecifyKind(selectedAtUtc, DateTimeKind.Utc);
    }

    /// <summary>
    /// Reject per BR-03. Recruiters may reject from Applied through Interviewing; reversing a
    /// Selected application requires manager authorization enforced by the service. Rejection is
    /// not permitted from Offered or later states.
    /// </summary>
    public void Reject(bool reversingSelection = false)
    {
        if (Status == ApplicationStatuses.Selected && !reversingSelection)
        {
            throw new ApplicationStateException(Status, "reject");
        }

        if (Status is not (ApplicationStatuses.Applied or ApplicationStatuses.Screening
            or ApplicationStatuses.Shortlisted or ApplicationStatuses.Interviewing
            or ApplicationStatuses.Selected))
        {
            throw new ApplicationStateException(Status, "reject");
        }

        Status = ApplicationStatuses.Rejected;
    }

    public void Withdraw()
    {
        if (!ApplicationStatuses.CanWithdraw(Status))
        {
            throw new ApplicationStateException(Status, "withdraw");
        }

        Status = ApplicationStatuses.Withdrawn;
    }

    public void MarkOffered()
    {
        if (Status != ApplicationStatuses.Selected)
        {
            throw new ApplicationStateException(Status, "release offer");
        }

        Status = ApplicationStatuses.Offered;
    }

    public void AcceptOffer()
    {
        if (Status != ApplicationStatuses.Offered)
        {
            throw new ApplicationStateException(Status, "accept offer");
        }

        Status = ApplicationStatuses.OfferAccepted;
    }

    public void ReturnToSelectedAfterOffer()
    {
        if (Status != ApplicationStatuses.Offered)
        {
            throw new ApplicationStateException(Status, "reopen selection");
        }

        Status = ApplicationStatuses.Selected;
    }

    public void ConfirmJoining(DateOnly actualJoiningDate, DateTime joinedAtUtc)
    {
        if (Status != ApplicationStatuses.OfferAccepted)
        {
            throw new ApplicationStateException(Status, "confirm joining");
        }

        Status = ApplicationStatuses.Joined;
        ActualJoiningDate = actualJoiningDate;
        JoinedAtUtc = DateTime.SpecifyKind(joinedAtUtc, DateTimeKind.Utc);
    }

    public void MarkNoShow()
    {
        if (Status != ApplicationStatuses.OfferAccepted)
        {
            throw new ApplicationStateException(Status, "mark no-show");
        }

        Status = ApplicationStatuses.NotJoined;
    }
}

/// <summary>Immutable application transition history row.</summary>
public sealed class ApplicationStatusHistory
{
    public long HistoryId { get; set; }

    public long ApplicationId { get; set; }

    public string? FromStatus { get; set; }

    public required string ToStatus { get; set; }

    public Guid? ActorUserId { get; set; }

    public string? Reason { get; set; }

    public DateTime OccurredAtUtc { get; set; }
}

/// <summary>Confidential internal recruiter note. Never exposed to candidates.</summary>
public sealed class ApplicationNote
{
    public long NoteId { get; set; }

    public long ApplicationId { get; set; }

    public Guid AuthorUserId { get; set; }

    public required string Body { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Raised when an application state transition is not permitted by BR-03.</summary>
public sealed class ApplicationStateException(string fromState, string action)
    : InvalidOperationException($"Application cannot '{action}' from state '{fromState}'.")
{
    public string FromState { get; } = fromState;

    public string Action { get; } = action;
}
