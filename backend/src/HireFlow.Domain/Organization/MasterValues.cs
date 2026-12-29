using HireFlow.Domain.Common;

namespace HireFlow.Domain.Organization;

public interface IMasterValue
{
    string Name { get; set; }
    bool IsActive { get; set; }
}

public interface ICodedMasterValue : IMasterValue
{
    string Code { get; set; }
}

public sealed class Location : AuditableEntity, IMasterValue
{
    public long LocationId { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Skill : AuditableEntity, IMasterValue
{
    public long SkillId { get; set; }
    public required string Name { get; set; }
    public string NormalizedName { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class EmploymentType : AuditableEntity, ICodedMasterValue
{
    public long EmploymentTypeId { get; set; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class WorkMode : AuditableEntity, ICodedMasterValue
{
    public long WorkModeId { get; set; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class InterviewType : AuditableEntity, ICodedMasterValue
{
    public long InterviewTypeId { get; set; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class RejectionReason : AuditableEntity, ICodedMasterValue
{
    public long RejectionReasonId { get; set; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public bool IsActive { get; set; } = true;
}
