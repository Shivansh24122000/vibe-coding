using HireFlow.Application.Authorization;

namespace HireFlow.UnitTests.Authorization;

public sealed class ResourceScopeEvaluatorTests
{
    private static readonly Guid ActorId = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherId = new("22222222-2222-4222-8222-222222222222");

    [Fact]
    public void Missing_permission_is_denied_even_for_admin_role()
    {
        var admin = new ActorAuthorizationContext(
            ActorId,
            new HashSet<string>(StringComparer.Ordinal) { PermissionCodes.UsersManage },
            new HashSet<string>(StringComparer.Ordinal) { AppRoles.Admin },
            DepartmentId: 7);
        var resource = new TestResource { OwnerUserId = ActorId, DepartmentId = 7 };
        var requirement = new ScopedPermissionRequirement(PermissionCodes.OfferCompensationRead, ResourceScopeKind.Ownership);

        Assert.False(ResourceScopeEvaluator.IsAllowed(admin, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(admin, null, new ScopedPermissionRequirement(
            PermissionCodes.UsersManage, ResourceScopeKind.Department)));
    }

    [Fact]
    public void Ownership_allows_only_the_owner_and_has_no_admin_bypass()
    {
        var owner = Actor(PermissionCodes.OfferAccept, AppRoles.Candidate);
        var adminWithPermission = Actor(PermissionCodes.OfferAccept, AppRoles.Admin, OtherId);
        var resource = new TestResource { OwnerUserId = ActorId };
        var requirement = new ScopedPermissionRequirement(PermissionCodes.OfferAccept, ResourceScopeKind.Ownership);

        Assert.True(ResourceScopeEvaluator.IsAllowed(owner, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(adminWithPermission, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(owner, new TestResource { OwnerUserId = OtherId }, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(owner, new TestResource(), requirement));
    }

    [Fact]
    public void Recruiter_assignment_requires_the_actor_in_the_assigned_set()
    {
        var assigned = Actor(PermissionCodes.ApplicationScreen, AppRoles.Recruiter);
        var unrelated = Actor(PermissionCodes.ApplicationScreen, AppRoles.Recruiter, OtherId);
        var adminWithPermission = Actor(PermissionCodes.ApplicationScreen, AppRoles.Admin, OtherId);
        var resource = new TestResource { AssignedRecruiterUserIds = [ActorId] };
        var requirement = new ScopedPermissionRequirement(PermissionCodes.ApplicationScreen, ResourceScopeKind.RecruiterAssignment);

        Assert.True(ResourceScopeEvaluator.IsAllowed(assigned, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(unrelated, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(adminWithPermission, resource, requirement));
    }

    [Fact]
    public void Department_scope_fails_closed_without_a_resolved_actor_department()
    {
        var manager = new ActorAuthorizationContext(
            ActorId,
            Set(PermissionCodes.ApplicationSelect),
            Set(AppRoles.Manager),
            DepartmentId: 3);
        var resource = new TestResource { DepartmentId = 3 };
        var requirement = new ScopedPermissionRequirement(PermissionCodes.ApplicationSelect, ResourceScopeKind.Department);

        Assert.True(ResourceScopeEvaluator.IsAllowed(manager, resource, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(manager, new TestResource { DepartmentId = 4 }, requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(manager, new TestResource(), requirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(
            new ActorAuthorizationContext(ActorId, Set(PermissionCodes.ApplicationSelect), Set(AppRoles.Admin)),
            resource,
            requirement));
    }

    [Fact]
    public void Panel_scope_requires_panel_assignment_and_workflow_scope_requires_an_allowed_state()
    {
        var interviewer = Actor(PermissionCodes.InterviewEvaluate, AppRoles.Interviewer);
        var resource = new TestResource { PanelUserIds = [ActorId], WorkflowState = "Scheduled" };
        var panelRequirement = new ScopedPermissionRequirement(PermissionCodes.InterviewEvaluate, ResourceScopeKind.PanelAssignment);
        var workflowRequirement = new ScopedPermissionRequirement(
            PermissionCodes.InterviewEvaluate,
            ResourceScopeKind.Workflow,
            AllowedWorkflowStates: ["Scheduled", "Confirmed"]);

        Assert.True(ResourceScopeEvaluator.IsAllowed(interviewer, resource, panelRequirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(interviewer, new TestResource
        {
            PanelUserIds = [OtherId],
        }, panelRequirement));
        Assert.True(ResourceScopeEvaluator.IsAllowed(interviewer, resource, workflowRequirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(
            interviewer,
            new TestResource { WorkflowState = "Completed" },
            workflowRequirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(
            interviewer,
            new TestResource { WorkflowState = "Scheduled" },
            new ScopedPermissionRequirement(PermissionCodes.InterviewEvaluate, ResourceScopeKind.Workflow)));
    }

    [Fact]
    public void Resume_document_scope_requires_permission_and_assignment_or_ownership()
    {
        var resource = new TestResource { OwnerUserId = OtherId, AssignedRecruiterUserIds = [ActorId] };
        var candidate = Actor(PermissionCodes.CandidateDocumentRead, AppRoles.Candidate);
        var recruiter = Actor(PermissionCodes.CandidateDocumentRead, AppRoles.Recruiter);
        var admin = Actor(PermissionCodes.UsersManage, AppRoles.Admin);
        var ownedRequirement = new ScopedPermissionRequirement(
            PermissionCodes.CandidateDocumentRead, ResourceScopeKind.Ownership);
        var recruiterRequirement = new ScopedPermissionRequirement(
            PermissionCodes.CandidateDocumentRead, ResourceScopeKind.RecruiterAssignment);

        Assert.False(ResourceScopeEvaluator.IsAllowed(candidate, resource, ownedRequirement));
        Assert.True(ResourceScopeEvaluator.IsAllowed(recruiter, resource, recruiterRequirement));
        Assert.False(ResourceScopeEvaluator.IsAllowed(admin, resource, recruiterRequirement));
    }

    private static ActorAuthorizationContext Actor(string permission, string role, Guid? userId = null) =>
        new(userId ?? ActorId, Set(permission), Set(role));

    private static HashSet<string> Set(params string[] values) =>
        values.ToHashSet(StringComparer.Ordinal);

    private sealed class TestResource : IScopedResource
    {
        public Guid? OwnerUserId { get; init; }

        public IReadOnlyCollection<Guid> AssignedRecruiterUserIds { get; init; } = [];

        public long? DepartmentId { get; init; }

        public IReadOnlyCollection<Guid> PanelUserIds { get; init; } = [];

        public string? WorkflowState { get; init; }
    }
}
