namespace HireFlow.Application.Admin;

/// <summary>
/// Admin staff-directory port. Commands and queries return sanitized projections only and never
/// expose password hashes, security stamps, tokens or Identity objects.
/// </summary>
public interface IUserDirectory
{
    Task<PagedResult<UserSummary>> ListUsersAsync(
        UserListQuery query,
        CancellationToken cancellationToken = default);

    Task<UserReferenceData> GetReferenceDataAsync(CancellationToken cancellationToken = default);

    Task<UserDetailResult> GetUserAsync(Guid userId, CancellationToken cancellationToken = default);

}

public interface IUserAdminService : IUserDirectory
{
    Task<UserDetailResult> CreateUserAsync(
        CreateStaffAccount command,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<UserDetailResult> UpdateUserAsync(
        Guid userId,
        UpdateStaffAccount command,
        byte[] expectedRowVersion,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<UserDetailResult> SetUserStatusAsync(
        Guid userId,
        bool isActive,
        byte[] expectedRowVersion,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);

    Task RevokeSessionsAsync(
        Guid userId,
        Guid actorUserId,
        string traceId,
        CancellationToken cancellationToken = default);
}

public sealed record UserListQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction,
    string? Search,
    bool? IsActive,
    string? Role,
    long? DepartmentId);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalRecords,
    int TotalPages);

public sealed record EmployeeProfileInput(
    string FullName,
    string EmployeeCode,
    long DepartmentId,
    long DesignationId,
    long? ManagerId);

public sealed record CreateStaffAccount(
    string Email,
    EmployeeProfileInput EmployeeProfile,
    IReadOnlyList<string> Roles);

public sealed record UpdateStaffAccount(
    EmployeeProfileInput EmployeeProfile,
    IReadOnlyList<string> Roles);

public sealed record EmployeeProfileSummary(
    long EmployeeId,
    string EmployeeCode,
    string FullName,
    long DepartmentId,
    string DepartmentName,
    long DesignationId,
    string DesignationName,
    long? ManagerId,
    string? ManagerName);

public sealed record UserSummary(
    Guid UserId,
    string Email,
    bool IsActive,
    bool EmailConfirmed,
    IReadOnlyList<string> Roles,
    EmployeeProfileSummary? EmployeeProfile);

public sealed record UserDetailResult(
    Guid UserId,
    string Email,
    bool IsActive,
    bool EmailConfirmed,
    IReadOnlyList<string> Roles,
    EmployeeProfileSummary? EmployeeProfile,
    byte[] RowVersion);

public sealed record DepartmentOption(long DepartmentId, string Code, string Name);

public sealed record DesignationOption(long DesignationId, string Name);

public sealed record ManagerOption(long EmployeeId, string FullName, string EmployeeCode);

public sealed record UserReferenceData(
    IReadOnlyList<string> Roles,
    IReadOnlyList<DepartmentOption> Departments,
    IReadOnlyList<DesignationOption> Designations,
    IReadOnlyList<ManagerOption> Managers);
