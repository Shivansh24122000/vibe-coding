using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Admin;

internal class UserDirectory : IUserDirectory
{
    protected readonly HireFlowDbContext Database;

    public UserDirectory(HireFlowDbContext database) => Database = database;

    public async Task<PagedResult<UserSummary>> ListUsersAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        var users = Staff();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            users = users.Where(user => user.Email.Contains(search)
                || (user.FullName != null && user.FullName.Contains(search))
                || (user.EmployeeCode != null && user.EmployeeCode.Contains(search)));
        }

        if (query.IsActive is bool isActive)
        {
            users = users.Where(user => user.IsActive == isActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var memberships = Memberships();
            users = users.Where(user => memberships.Any(role => role.UserId == user.UserId && role.Name == query.Role));
        }

        if (query.DepartmentId is long departmentId)
        {
            users = users.Where(user => user.DepartmentId == departmentId);
        }

        var descending = query.Direction == "desc";
        var ordered = (query.Sort, descending) switch
        {
            ("fullName", true) => users.OrderByDescending(user => user.FullName ?? user.Email),
            ("fullName", false) => users.OrderBy(user => user.FullName ?? user.Email),
            (_, true) => users.OrderByDescending(user => user.Email),
            _ => users.OrderBy(user => user.Email),
        };

        var total = await users.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        var rows = offset >= total ? [] : await Project(ordered.ThenBy(user => user.UserId)
            .Skip((int)offset).Take(query.PageSize)).ToArrayAsync(cancellationToken);
        var items = rows.Select(user => new UserSummary(user.UserId, user.Email, user.IsActive,
            user.EmailConfirmed, user.Roles, user.EmployeeProfile)).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<UserDetailResult> GetUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await Project(Staff().Where(user => user.UserId == userId)).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundAppException("Staff account was not found.");

    public async Task<UserReferenceData> GetReferenceDataAsync(CancellationToken cancellationToken)
    {
        var departments = await Database.Set<Department>().AsNoTracking().Where(item => item.IsActive)
            .OrderBy(item => item.Name).ThenBy(item => item.DepartmentId)
            .Select(item => new DepartmentOption(item.DepartmentId, item.Code, item.Name)).ToArrayAsync(cancellationToken);
        var designations = await Database.Set<Designation>().AsNoTracking().Where(item => item.IsActive)
            .OrderBy(item => item.Name).ThenBy(item => item.DesignationId)
            .Select(item => new DesignationOption(item.DesignationId, item.Name)).ToArrayAsync(cancellationToken);
        var managers = await (
            from employee in Database.Set<EmployeeProfile>().AsNoTracking()
            join user in Database.Users on employee.UserId equals user.Id
            where user.IsActive
            orderby employee.FullName, employee.EmployeeId
            select new ManagerOption(employee.EmployeeId, employee.FullName, employee.EmployeeCode))
            .ToArrayAsync(cancellationToken);

        return new(AppRoles.All.Where(role => role != AppRoles.Candidate).Order(StringComparer.Ordinal).ToArray(),
            departments, designations, managers);
    }

    private IQueryable<StaffRow> Staff() =>
        from user in Database.Users.AsNoTracking()
        where Memberships().Any(role => role.UserId == user.Id)
        join employee in Database.Set<EmployeeProfile>() on user.Id equals employee.UserId into employees
        from employee in employees.DefaultIfEmpty()
        join department in Database.Set<Department>() on employee.DepartmentId equals department.DepartmentId into departments
        from department in departments.DefaultIfEmpty()
        join designation in Database.Set<Designation>() on employee.DesignationId equals designation.DesignationId into designations
        from designation in designations.DefaultIfEmpty()
        join manager in Database.Set<EmployeeProfile>() on employee.ManagerId equals (long?)manager.EmployeeId into managers
        from manager in managers.DefaultIfEmpty()
        select new StaffRow
        {
            UserId = user.Id,
            Email = user.Email ?? "",
            IsActive = user.IsActive,
            EmailConfirmed = user.EmailConfirmed,
            EmployeeId = (long?)employee.EmployeeId,
            EmployeeCode = employee.EmployeeCode,
            FullName = employee.FullName,
            DepartmentId = (long?)employee.DepartmentId,
            DepartmentName = department.Name,
            DesignationId = (long?)employee.DesignationId,
            DesignationName = designation.Name,
            ManagerId = employee.ManagerId,
            ManagerName = manager.FullName,
            RowVersion = user.RowVersion,
        };

    private IQueryable<StaffMembership> Memberships() =>
        from membership in Database.UserRoles
        join role in Database.Roles on membership.RoleId equals role.Id
        where role.Name != null && role.Name != AppRoles.Candidate
        select new StaffMembership { UserId = membership.UserId, Name = role.Name! };

    private IQueryable<UserDetailResult> Project(IQueryable<StaffRow> users)
    {
        var memberships = Memberships();
        return users.Select(user => new UserDetailResult(
            user.UserId, user.Email, user.IsActive, user.EmailConfirmed,
            memberships.Where(role => role.UserId == user.UserId).OrderBy(role => role.Name)
                .Select(role => role.Name).ToArray(),
            user.EmployeeId == null ? null : new EmployeeProfileSummary(
                user.EmployeeId.Value, user.EmployeeCode!, user.FullName!, user.DepartmentId!.Value,
                user.DepartmentName!, user.DesignationId!.Value, user.DesignationName!, user.ManagerId, user.ManagerName),
            user.RowVersion));
    }

    private sealed class StaffMembership
    {
        public Guid UserId { get; init; }
        public required string Name { get; init; }
    }

    private sealed class StaffRow
    {
        public Guid UserId { get; init; }
        public required string Email { get; init; }
        public bool IsActive { get; init; }
        public bool EmailConfirmed { get; init; }
        public long? EmployeeId { get; init; }
        public string? EmployeeCode { get; init; }
        public string? FullName { get; init; }
        public long? DepartmentId { get; init; }
        public string? DepartmentName { get; init; }
        public long? DesignationId { get; init; }
        public string? DesignationName { get; init; }
        public long? ManagerId { get; init; }
        public string? ManagerName { get; init; }
        public required byte[] RowVersion { get; init; }
    }
}
