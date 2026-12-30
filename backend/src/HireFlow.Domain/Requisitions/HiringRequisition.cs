using HireFlow.Domain.Common;

namespace HireFlow.Domain.Requisitions;

/// <summary>Canonical requisition status strings from BusinessRules BR-01.</summary>
public static class RequisitionStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Returned = "Returned";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } =
        [Draft, Submitted, Returned, Approved, Rejected, Cancelled];

    public static bool IsTerminal(string status) => status is Rejected or Cancelled;
}

/// <summary>Allowed requisition priority values.</summary>
public static class RequisitionPriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Urgent = "Urgent";

    public static IReadOnlyList<string> All { get; } = [Low, Medium, High, Urgent];

    public static bool IsKnown(string priority) => All.Contains(priority, StringComparer.Ordinal);
}

/// <summary>Decision values recorded in the immutable requisition approval history.</summary>
public static class RequisitionDecisions
{
    public const string Submitted = RequisitionStatuses.Submitted;
    public const string Approved = RequisitionStatuses.Approved;
    public const string Returned = RequisitionStatuses.Returned;
    public const string Rejected = RequisitionStatuses.Rejected;
    public const string Cancelled = RequisitionStatuses.Cancelled;

    public static IReadOnlyList<string> All { get; } =
        [Submitted, Approved, Returned, Rejected, Cancelled];
}

/// <summary>
/// Hiring requisition aggregate. State transitions implement BusinessRules BR-01 and never allow
/// edits once a record leaves Draft/Returned (approved records are immutable in MVP).
/// </summary>
public sealed class HiringRequisition : AuditableEntity
{
    public long RequisitionId { get; set; }

    public required string RequestNo { get; set; }

    public long DepartmentId { get; set; }

    public long DesignationId { get; set; }

    public long EmploymentTypeId { get; set; }

    public long RequestedByEmployeeId { get; set; }

    public int VacancyCount { get; set; }

    public int MinExperienceMonths { get; set; }

    public int MaxExperienceMonths { get; set; }

    public decimal SalaryMin { get; set; }

    public decimal SalaryMax { get; set; }

    public required string Currency { get; set; }

    public required string Priority { get; set; }

    public required string Reason { get; set; }

    public DateOnly ExpectedJoiningDate { get; set; }

    public string Status { get; set; } = RequisitionStatuses.Draft;

    /// <summary>Increments on every content revision so approvals can be matched to a revision.</summary>
    public int RequestVersion { get; set; } = 1;

    public DateTime? ApprovedAtUtc { get; set; }

    public ICollection<RequisitionSkill> Skills { get; set; } = [];

    public ICollection<RequisitionApproval> Approvals { get; set; } = [];

    public bool IsEditable => Status is RequisitionStatuses.Draft or RequisitionStatuses.Returned;

    public static bool IsEditableState(string status) => status is RequisitionStatuses.Draft or RequisitionStatuses.Returned;

    /// <summary>Replaces editable fields on Draft/Returned requisitions and records a new revision.</summary>
    public void Revise(
        long departmentId,
        long designationId,
        long employmentTypeId,
        int vacancyCount,
        int minExperienceMonths,
        int maxExperienceMonths,
        decimal salaryMin,
        decimal salaryMax,
        string currency,
        string priority,
        string reason,
        DateOnly expectedJoiningDate)
    {
        if (!IsEditable)
        {
            throw new RequisitionStateException(Status, "edit");
        }

        DepartmentId = departmentId;
        DesignationId = designationId;
        EmploymentTypeId = employmentTypeId;
        VacancyCount = vacancyCount;
        MinExperienceMonths = minExperienceMonths;
        MaxExperienceMonths = maxExperienceMonths;
        SalaryMin = salaryMin;
        SalaryMax = salaryMax;
        Currency = currency;
        Priority = priority;
        Reason = reason;
        ExpectedJoiningDate = expectedJoiningDate;
        RequestVersion += 1;
    }

    public void Submit()
    {
        if (!IsEditable)
        {
            throw new RequisitionStateException(Status, "submit");
        }

        Status = RequisitionStatuses.Submitted;
    }

    public void Approve(DateTime actedAtUtc)
    {
        RequireSubmitted("approve");
        Status = RequisitionStatuses.Approved;
        ApprovedAtUtc = DateTime.SpecifyKind(actedAtUtc, DateTimeKind.Utc);
    }

    public void Return()
    {
        RequireSubmitted("return");
        Status = RequisitionStatuses.Returned;
    }

    public void Reject()
    {
        RequireSubmitted("reject");
        Status = RequisitionStatuses.Rejected;
    }

    public void Cancel()
    {
        if (Status is not (RequisitionStatuses.Draft or RequisitionStatuses.Returned or RequisitionStatuses.Approved))
        {
            throw new RequisitionStateException(Status, "cancel");
        }

        Status = RequisitionStatuses.Cancelled;
    }

    private void RequireSubmitted(string action)
    {
        if (Status != RequisitionStatuses.Submitted)
        {
            throw new RequisitionStateException(Status, action);
        }
    }
}

/// <summary>Requisition/skill join row; the requirement flag defaults to required.</summary>
public sealed class RequisitionSkill
{
    public long RequisitionId { get; set; }

    public long SkillId { get; set; }

    public bool Required { get; set; } = true;
}

/// <summary>
/// Immutable transition/decision history row. Reasons are kept here (bounded free text) rather than
/// in the generic audit log.
/// </summary>
public sealed class RequisitionApproval
{
    public long ApprovalId { get; set; }

    public long RequisitionId { get; set; }

    public int RequestVersion { get; set; }

    public Guid ActorUserId { get; set; }

    public required string Decision { get; set; }

    public string? Reason { get; set; }

    public DateTime ActedAtUtc { get; set; }
}

/// <summary>Raised when a requisition state transition is not permitted by BR-01.</summary>
public sealed class RequisitionStateException(string fromState, string action)
    : InvalidOperationException($"Requisition cannot '{action}' from state '{fromState}'.")
{
    public string FromState { get; } = fromState;

    public string Action { get; } = action;
}
