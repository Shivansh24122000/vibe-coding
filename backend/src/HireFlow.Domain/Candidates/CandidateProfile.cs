using HireFlow.Domain.Common;

namespace HireFlow.Domain.Candidates;

public sealed class CandidateProfile : AuditableEntity
{
    public long CandidateId { get; set; }
    public Guid UserId { get; set; }
    public required string FullName { get; set; }
    public string? Phone { get; set; }
    public string? Location { get; set; }
    public string? CurrentDesignation { get; set; }
    public int ExperienceMonths { get; set; }
    public decimal? ExpectedSalary { get; set; }
    public string? Currency { get; set; }
    public int? NoticeDays { get; set; }
    public string? PortfolioUrl { get; set; }
    public string? LinkedInUrl { get; set; }

    public ICollection<CandidateEducation> Education { get; set; } = [];
    public ICollection<CandidateExperience> Experience { get; set; } = [];
    public ICollection<CandidateSkill> Skills { get; set; } = [];
    public ICollection<CandidateDocument> Documents { get; set; } = [];
}

public sealed class CandidateEducation : AuditableEntity
{
    public long EducationId { get; set; }
    public long CandidateId { get; set; }
    public required string Degree { get; set; }
    public required string Institution { get; set; }
    public int PassingYear { get; set; }
}

public sealed class CandidateExperience : AuditableEntity
{
    public long ExperienceId { get; set; }
    public long CandidateId { get; set; }
    public required string Company { get; set; }
    public required string Designation { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
}

public sealed class CandidateSkill
{
    public long CandidateId { get; set; }
    public long SkillId { get; set; }
}

/// <summary>Canonical upload scan states. Only Ready documents are downloadable.</summary>
public static class CandidateDocumentScanStatuses
{
    public const string Quarantined = "Quarantined";
    public const string Ready = "Ready";
    public const string Rejected = "Rejected";

    public static readonly IReadOnlyList<string> All = [Quarantined, Ready, Rejected];
}

public sealed class CandidateDocument : AuditableEntity
{
    public long DocumentId { get; set; }
    public long CandidateId { get; set; }
    public int VersionNo { get; set; }
    public required string ObjectKey { get; set; }
    public required string OriginalName { get; set; }
    public required string ContentType { get; set; }
    public long ByteSize { get; set; }
    public byte[] Sha256 { get; set; } = [];
    public string ScanStatus { get; set; } = CandidateDocumentScanStatuses.Quarantined;
    public DateTime UploadedAtUtc { get; set; }

    public CandidateProfile? Candidate { get; set; }
}
