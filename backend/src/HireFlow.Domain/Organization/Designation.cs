using HireFlow.Domain.Common;

namespace HireFlow.Domain.Organization;

/// <summary>Organization designation master. Referenced records are deactivated, never deleted.</summary>
public sealed class Designation : AuditableEntity, IMasterValue
{
    public long DesignationId { get; set; }

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;
}
