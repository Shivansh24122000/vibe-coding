namespace HireFlow.Application.Authorization;

/// <summary>
/// Canonical internal and candidate role names. Roles are stored in ASP.NET Core Identity and
/// mapped to permissions through the Permissions/RolePermissions tables.
/// </summary>
public static class AppRoles
{
    public const string Admin = "Admin";
    public const string HrHead = "HR Head";
    public const string Recruiter = "Recruiter";
    public const string Manager = "Manager";
    public const string Interviewer = "Interviewer";
    public const string Candidate = "Candidate";

    public static IReadOnlyList<string> All { get; } =
        [Admin, HrHead, Recruiter, Manager, Interviewer, Candidate];
}

/// <summary>
/// Stable permission codes. Policies check these codes together with resource scope; the Admin
/// role is never granted an implicit bypass for compensation or candidate documents.
/// </summary>
public static class PermissionCodes
{
    public const string UsersRead = "Users.Read";
    public const string UsersManage = "Users.Manage";
    public const string RolesManage = "Roles.Manage";
    public const string MastersRead = "Masters.Read";
    public const string MastersManage = "Masters.Manage";
    public const string RequisitionRead = "Requisition.Read";
    public const string RequisitionCreate = "Requisition.Create";
    public const string RequisitionApprove = "Requisition.Approve";
    public const string JobRead = "Job.Read";
    public const string JobManage = "Job.Manage";
    public const string ApplicationApply = "Application.Apply";
    public const string ApplicationRead = "Application.Read";
    public const string ApplicationScreen = "Application.Screen";
    public const string ApplicationSelect = "Application.Select";
    public const string InterviewSchedule = "Interview.Schedule";
    public const string InterviewConfirm = "Interview.Confirm";
    public const string InterviewEvaluate = "Interview.Evaluate";
    public const string OfferPrepare = "Offer.Prepare";
    public const string OfferCompensationRead = "Offer.CompensationRead";
    public const string OfferApprove = "Offer.Approve";
    public const string OfferAccept = "Offer.Accept";
    public const string CandidateDocumentRead = "CandidateDocument.Read";
    public const string ReportRead = "Report.Read";
    public const string AuditRead = "Audit.Read";
}

public sealed record PermissionDefinition(int Id, string Code, string Description);

/// <summary>
/// Seeded permission catalog and six-role mappings derived from FRD section 2 and Security
/// section 4. Scope (ownership, recruiter/panel assignment, department, workflow) is enforced
/// separately by resource-scoped policies and is intentionally not encoded here.
/// </summary>
public static class PermissionCatalog
{
    public static IReadOnlyList<PermissionDefinition> Definitions { get; } =
    [
        new(1, PermissionCodes.UsersRead, "Read internal user accounts."),
        new(2, PermissionCodes.UsersManage, "Create, update, activate and deactivate internal user accounts."),
        new(3, PermissionCodes.RolesManage, "View the permission catalog and manage role-permission mappings."),
        new(4, PermissionCodes.MastersRead, "Read master data values."),
        new(5, PermissionCodes.MastersManage, "Create and update master data values."),
        new(6, PermissionCodes.RequisitionRead, "Read hiring requisitions within assigned scope."),
        new(7, PermissionCodes.RequisitionCreate, "Create and submit department hiring requisitions."),
        new(8, PermissionCodes.RequisitionApprove, "Approve, return or reject hiring requisitions."),
        new(9, PermissionCodes.JobRead, "Read job openings within assigned scope."),
        new(10, PermissionCodes.JobManage, "Create, publish, hold, resume, close and cancel assigned jobs."),
        new(11, PermissionCodes.ApplicationApply, "Apply for published jobs and manage own applications."),
        new(12, PermissionCodes.ApplicationRead, "Read applications within assigned scope."),
        new(13, PermissionCodes.ApplicationScreen, "Screen, shortlist and reject applications for assigned jobs."),
        new(14, PermissionCodes.ApplicationSelect, "Select a candidate for a department."),
        new(15, PermissionCodes.InterviewSchedule, "Schedule and manage interviews for assigned applications."),
        new(16, PermissionCodes.InterviewConfirm, "Confirm attendance for own scheduled interview."),
        new(17, PermissionCodes.InterviewEvaluate, "Submit evaluations for assigned interview panel."),
        new(18, PermissionCodes.OfferPrepare, "Prepare and release offers for assigned applications."),
        new(19, PermissionCodes.OfferCompensationRead, "Read offer compensation within authorized scope."),
        new(20, PermissionCodes.OfferApprove, "Approve, return or reject offers."),
        new(21, PermissionCodes.OfferAccept, "Accept or decline own released offer."),
        new(22, PermissionCodes.CandidateDocumentRead, "Download candidate documents within authorized scope."),
        new(23, PermissionCodes.ReportRead, "Read recruitment reports within authorized scope."),
        new(24, PermissionCodes.AuditRead, "Read audit logs within authorized scope."),
    ];

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> RolePermissions { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [AppRoles.Admin] =
            [
                PermissionCodes.UsersRead,
                PermissionCodes.UsersManage,
                PermissionCodes.RolesManage,
                PermissionCodes.MastersRead,
                PermissionCodes.MastersManage,
                PermissionCodes.ReportRead,
                PermissionCodes.AuditRead,
            ],
            [AppRoles.HrHead] =
            [
                PermissionCodes.UsersRead,
                PermissionCodes.MastersRead,
                PermissionCodes.RequisitionRead,
                PermissionCodes.RequisitionApprove,
                PermissionCodes.JobRead,
                PermissionCodes.ApplicationRead,
                PermissionCodes.OfferCompensationRead,
                PermissionCodes.OfferApprove,
                PermissionCodes.ReportRead,
                PermissionCodes.AuditRead,
            ],
            [AppRoles.Recruiter] =
            [
                PermissionCodes.UsersRead,
                PermissionCodes.MastersRead,
                PermissionCodes.RequisitionRead,
                PermissionCodes.JobRead,
                PermissionCodes.JobManage,
                PermissionCodes.ApplicationRead,
                PermissionCodes.ApplicationScreen,
                PermissionCodes.InterviewSchedule,
                PermissionCodes.InterviewEvaluate,
                PermissionCodes.OfferPrepare,
                PermissionCodes.OfferCompensationRead,
                PermissionCodes.CandidateDocumentRead,
                PermissionCodes.ReportRead,
            ],
            [AppRoles.Manager] =
            [
                PermissionCodes.UsersRead,
                PermissionCodes.MastersRead,
                PermissionCodes.RequisitionRead,
                PermissionCodes.RequisitionCreate,
                PermissionCodes.JobRead,
                PermissionCodes.ApplicationRead,
                PermissionCodes.ApplicationSelect,
                PermissionCodes.InterviewEvaluate,
                PermissionCodes.CandidateDocumentRead,
                PermissionCodes.ReportRead,
            ],
            [AppRoles.Interviewer] =
            [
                PermissionCodes.ApplicationRead,
                PermissionCodes.InterviewEvaluate,
                PermissionCodes.CandidateDocumentRead,
                PermissionCodes.ReportRead,
            ],
            [AppRoles.Candidate] =
            [
                PermissionCodes.ApplicationApply,
                PermissionCodes.InterviewConfirm,
                PermissionCodes.OfferAccept,
                PermissionCodes.CandidateDocumentRead,
            ],
        };

    public static IReadOnlySet<string> AllCodes { get; } =
        Definitions.Select(definition => definition.Code).ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string code) => AllCodes.Contains(code);
}
