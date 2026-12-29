using HireFlow.Domain.Common;

namespace HireFlow.Domain.Organization;

/// <summary>Organization department master. Referenced records are deactivated, never deleted.</summary>
public sealed class Department : AuditableEntity, ICodedMasterValue
{
    public long DepartmentId { get; set; }

    public required string Code { get; set; }

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;
}
