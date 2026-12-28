using HireFlow.Application.Authorization;

namespace HireFlow.UnitTests.Authorization;

public sealed class PermissionCatalogTests
{
    [Fact]
    public void Catalog_has_unique_codes_ids_and_every_role_mapping_references_known_codes()
    {
        var definitions = PermissionCatalog.Definitions;

        Assert.Equal(24, definitions.Count);
        Assert.Equal(definitions.Count, definitions.Select(definition => definition.Id).Distinct().Count());
        Assert.Equal(definitions.Count, definitions.Select(definition => definition.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.All(definitions, definition =>
        {
            Assert.True(definition.Id > 0);
            Assert.False(string.IsNullOrWhiteSpace(definition.Code));
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
        });

        Assert.Equal(AppRoles.All.Order(), PermissionCatalog.RolePermissions.Keys.Order());
        Assert.All(PermissionCatalog.RolePermissions.Values, mappings =>
        {
            Assert.NotEmpty(mappings);
            Assert.All(mappings, code => Assert.True(PermissionCatalog.IsKnown(code), $"Unknown permission code '{code}'."));
        });
        Assert.All(AppRoles.All, role => Assert.Contains(role, PermissionCatalog.RolePermissions.Keys));
    }

    [Fact]
    public void Candidate_role_is_limited_to_candidate_self_service_permissions()
    {
        var candidate = PermissionCatalog.RolePermissions[AppRoles.Candidate];

        Assert.Equal(
            [
                PermissionCodes.ApplicationApply,
                PermissionCodes.CandidateDocumentRead,
                PermissionCodes.InterviewConfirm,
                PermissionCodes.OfferAccept,
            ],
            candidate.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(PermissionCodes.UsersRead, candidate);
        Assert.DoesNotContain(PermissionCodes.UsersManage, candidate);
        Assert.DoesNotContain(PermissionCodes.AuditRead, candidate);
    }

    [Fact]
    public void Admin_role_has_no_implicit_compensation_or_resume_permission()
    {
        var admin = PermissionCatalog.RolePermissions[AppRoles.Admin];

        Assert.Contains(PermissionCodes.UsersManage, admin);
        Assert.Contains(PermissionCodes.RolesManage, admin);
        Assert.Contains(PermissionCodes.MastersManage, admin);
        Assert.Contains(PermissionCodes.AuditRead, admin);
        Assert.DoesNotContain(PermissionCodes.OfferCompensationRead, admin);
        Assert.DoesNotContain(PermissionCodes.CandidateDocumentRead, admin);
        Assert.DoesNotContain(PermissionCodes.OfferApprove, admin);
    }

    [Fact]
    public void Approval_and_compensation_permissions_follow_the_role_matrix()
    {
        var hrHead = PermissionCatalog.RolePermissions[AppRoles.HrHead];
        var recruiter = PermissionCatalog.RolePermissions[AppRoles.Recruiter];
        var manager = PermissionCatalog.RolePermissions[AppRoles.Manager];

        Assert.Contains(PermissionCodes.RequisitionApprove, hrHead);
        Assert.Contains(PermissionCodes.OfferApprove, hrHead);
        Assert.Contains(PermissionCodes.OfferCompensationRead, hrHead);
        Assert.DoesNotContain(PermissionCodes.RequisitionCreate, hrHead);

        Assert.Contains(PermissionCodes.RequisitionCreate, manager);
        Assert.Contains(PermissionCodes.ApplicationSelect, manager);
        Assert.DoesNotContain(PermissionCodes.OfferCompensationRead, manager);

        Assert.Contains(PermissionCodes.OfferPrepare, recruiter);
        Assert.Contains(PermissionCodes.OfferCompensationRead, recruiter);
        Assert.DoesNotContain(PermissionCodes.OfferApprove, recruiter);
    }
}
