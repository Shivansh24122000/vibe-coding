using HireFlow.Application.Authorization;
using Microsoft.AspNetCore.Identity;

namespace HireFlow.Infrastructure.Authorization;

/// <summary>
/// Deterministic identifiers for the six system roles so EF Core seed data stays stable across
/// migrations. Candidate keeps its original identifier from the CandidateIdentity migration.
/// </summary>
public static class RoleSeedData
{
    public static IReadOnlyDictionary<string, Guid> RoleIds { get; } =
        new Dictionary<string, Guid>(StringComparer.Ordinal)
        {
            [AppRoles.Admin] = new("8f2f4f3b-7a31-4f3e-9d55-0f8c1b6a1a01"),
            [AppRoles.HrHead] = new("4b9d5d0c-2d61-42f8-a9d4-1f6c2a7b2b02"),
            [AppRoles.Recruiter] = new("c7a6e5f4-1b92-4c3d-8e21-2a7d3b8c3c03"),
            [AppRoles.Manager] = new("2e8c9b1a-6d43-4a7e-b5f2-3b8e4c9d4d04"),
            [AppRoles.Interviewer] = new("9a1d2c3e-4f54-4b8a-8c63-4c9f5d0e5e05"),
            [AppRoles.Candidate] = new("1f3bfc63-9199-4258-a2d0-43aa735cba37"),
        };

    public static IReadOnlyList<IdentityRole<Guid>> Roles { get; } =
        AppRoles.All.Select(roleName => new IdentityRole<Guid>
        {
            Id = RoleIds[roleName],
            Name = roleName,
            NormalizedName = roleName.ToUpperInvariant(),
            ConcurrencyStamp = roleName switch
            {
                AppRoles.Candidate => "ac785ec8-1221-48bc-90d3-f23286d10f85",
                AppRoles.Admin => "b1a2c3d4-0001-4000-8000-000000000001",
                AppRoles.HrHead => "b1a2c3d4-0002-4000-8000-000000000002",
                AppRoles.Recruiter => "b1a2c3d4-0003-4000-8000-000000000003",
                AppRoles.Manager => "b1a2c3d4-0004-4000-8000-000000000004",
                AppRoles.Interviewer => "b1a2c3d4-0005-4000-8000-000000000005",
                _ => throw new InvalidOperationException($"No seed metadata for role '{roleName}'."),
            },
        }).ToArray();
}
