using HireFlow.Domain.Common;

namespace HireFlow.Domain.Candidates;

public sealed class CandidateProfile : AuditableEntity
{
    public long CandidateId { get; set; }
    public Guid UserId { get; set; }
    public required string FullName { get; set; }
}
