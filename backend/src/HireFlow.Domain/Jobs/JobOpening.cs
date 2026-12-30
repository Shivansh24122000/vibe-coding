using HireFlow.Domain.Common;

namespace HireFlow.Domain.Jobs;

/// <summary>Canonical job opening status strings from BusinessRules BR-02.</summary>
public static class JobStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string OnHold = "OnHold";
    public const string Closed = "Closed";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Published, OnHold, Closed, Cancelled];

    public static bool IsTerminal(string status) => status is Closed or Cancelled;

    public static bool IsEditable(string status) => status is Draft or Published or OnHold;
}

/// <summary>
/// Job opening aggregate funded by an approved hiring requisition. State transitions implement
/// BusinessRules BR-02; publication conditions (approved requisition, allocation cap, future
/// deadline, assigned recruiter) are enforced by the application service inside a transaction.
/// </summary>
public sealed class JobOpening : AuditableEntity
{
    public long JobId { get; set; }

    public long RequisitionId { get; set; }

    public required string JobNo { get; set; }

    public required string Slug { get; set; }

    public required string Title { get; set; }

    public required string Description { get; set; }

    public long LocationId { get; set; }

    public long WorkModeId { get; set; }

    public int AllocatedVacancies { get; set; }

    public DateTime DeadlineUtc { get; set; }

    public string Status { get; set; } = JobStatuses.Draft;

    public DateTime? PublishedAtUtc { get; set; }

    public ICollection<JobSkill> Skills { get; set; } = [];

    public ICollection<JobRecruiter> Recruiters { get; set; } = [];

    public bool IsEditable => JobStatuses.IsEditable(Status);

    public static bool IsEditableState(string status) => JobStatuses.IsEditable(status);

    /// <summary>Replaces editable job fields. Closed and Cancelled jobs are terminal.</summary>
    public void Revise(
        string title,
        string slug,
        string description,
        long locationId,
        long workModeId,
        int allocatedVacancies,
        DateTime deadlineUtc)
    {
        if (!IsEditable)
        {
            throw new JobStateException(Status, "edit");
        }

        Title = title;
        Slug = slug;
        Description = description;
        LocationId = locationId;
        WorkModeId = workModeId;
        AllocatedVacancies = allocatedVacancies;
        DeadlineUtc = DateTime.SpecifyKind(deadlineUtc, DateTimeKind.Utc);
    }

    public void Publish(DateTime publishedAtUtc)
    {
        RequireState(JobStatuses.Draft, "publish");
        Status = JobStatuses.Published;
        PublishedAtUtc = DateTime.SpecifyKind(publishedAtUtc, DateTimeKind.Utc);
    }

    public void Hold()
    {
        RequireState(JobStatuses.Published, "hold");
        Status = JobStatuses.OnHold;
    }

    public void Resume(DateTime resumedAtUtc)
    {
        RequireState(JobStatuses.OnHold, "resume");
        Status = JobStatuses.Published;
        PublishedAtUtc ??= DateTime.SpecifyKind(resumedAtUtc, DateTimeKind.Utc);
    }

    public void Close()
    {
        if (Status is not (JobStatuses.Published or JobStatuses.OnHold))
        {
            throw new JobStateException(Status, "close");
        }

        Status = JobStatuses.Closed;
    }

    public void Cancel()
    {
        if (Status is not (JobStatuses.Draft or JobStatuses.Published or JobStatuses.OnHold))
        {
            throw new JobStateException(Status, "cancel");
        }

        Status = JobStatuses.Cancelled;
    }

    private void RequireState(string expected, string action)
    {
        if (Status != expected)
        {
            throw new JobStateException(Status, action);
        }
    }
}

/// <summary>Job/skill join row; the requirement flag defaults to required.</summary>
public sealed class JobSkill
{
    public long JobId { get; set; }

    public long SkillId { get; set; }

    public bool Required { get; set; } = true;
}

/// <summary>Assigned recruiter for a job; scope is derived from these rows.</summary>
public sealed class JobRecruiter
{
    public long JobId { get; set; }

    public long EmployeeId { get; set; }
}

/// <summary>Raised when a job state transition is not permitted by BR-02.</summary>
public sealed class JobStateException(string fromState, string action)
    : InvalidOperationException($"Job cannot '{action}' from state '{fromState}'.")
{
    public string FromState { get; } = fromState;

    public string Action { get; } = action;
}
