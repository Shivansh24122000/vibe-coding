using HireFlow.Domain.Common;

namespace HireFlow.Domain.Organization;

/// <summary>
/// Internal staff employee profile linked one-to-one with an Identity user. UserId stays unique and
/// historical references are restricted from deletion.
/// </summary>
public sealed class EmployeeProfile : AuditableEntity
{
    public long EmployeeId { get; set; }

    public Guid UserId { get; set; }

    public long DepartmentId { get; set; }

    public long DesignationId { get; set; }

    public required string EmployeeCode { get; set; }

    public long? ManagerId { get; set; }

    public required string FullName { get; set; }
}
