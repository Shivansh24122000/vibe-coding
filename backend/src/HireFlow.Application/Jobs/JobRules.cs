using System.Text.Json;
using System.Text.RegularExpressions;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Jobs;

namespace HireFlow.Application.Jobs;

/// <summary>
/// Pure job input rules shared by commands, public query validation and unit tests: bounded
/// title/description, lowercase URL-safe slug, positive allocations, required deadline, distinct
/// skills and assigned recruiters, and bounded transition reasons. Master activity, recruiter
/// assignment and database uniqueness are validated by the persistence service.
/// </summary>
public static partial class JobRules
{
    public const int MaxTitleLength = 200;
    public const int MaxSlugLength = 160;
    public const int MaxDescriptionLength = 4000;
    public const int MaxReasonLength = 1000;

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] PublicSortFields = ["publishedAtUtc", "deadlineUtc", "title"];

    public static JobContent NormalizeAndValidate(JobContent content)
    {
        var errors = new Dictionary<string, string[]>();
        var title = content.Title?.Trim() ?? string.Empty;
        var slug = content.Slug?.Trim().ToLowerInvariant() ?? string.Empty;
        var description = content.Description?.Trim() ?? string.Empty;
        var deadline = DateTime.SpecifyKind(content.DeadlineUtc, DateTimeKind.Utc);

        if (content.RequisitionId <= 0)
        {
            Add(errors, "requisitionId", "Select an approved requisition.");
        }

        if (title.Length is 0 or > MaxTitleLength)
        {
            Add(errors, "title", $"Enter a title up to {MaxTitleLength} characters.");
        }

        if (slug.Length is 0 or > MaxSlugLength || !SlugPattern().IsMatch(slug))
        {
            Add(errors, "slug", "Use a lowercase URL slug containing letters, digits and single hyphens.");
        }

        if (description.Length is 0 or > MaxDescriptionLength)
        {
            Add(errors, "description", $"Enter a description up to {MaxDescriptionLength} characters.");
        }

        if (content.LocationId <= 0)
        {
            Add(errors, "locationId", "Select an active location.");
        }

        if (content.WorkModeId <= 0)
        {
            Add(errors, "workModeId", "Select an active work mode.");
        }

        if (content.AllocatedVacancies <= 0)
        {
            Add(errors, "allocatedVacancies", "Allocated vacancies must be greater than zero.");
        }

        if (content.DeadlineUtc == default)
        {
            Add(errors, "deadlineUtc", "Enter an application deadline.");
        }

        var skillIds = content.SkillIds ?? [];
        if (skillIds.Count == 0)
        {
            Add(errors, "skillIds", "Select at least one skill.");
        }
        else if (skillIds.Any(id => id <= 0) || skillIds.Distinct().Count() != skillIds.Count)
        {
            Add(errors, "skillIds", "Select distinct valid skills.");
        }

        var recruiterIds = content.RecruiterIds ?? [];
        if (recruiterIds.Count == 0)
        {
            Add(errors, "recruiterIds", "Assign at least one recruiter.");
        }
        else if (recruiterIds.Any(id => id <= 0) || recruiterIds.Distinct().Count() != recruiterIds.Count)
        {
            Add(errors, "recruiterIds", "Select distinct valid recruiters.");
        }

        if (errors.Count > 0)
        {
            throw new ValidationAppException("One or more job fields are invalid.", errors, "JOB_INVALID");
        }

        return content with
        {
            Title = title,
            Slug = slug,
            Description = description,
            DeadlineUtc = deadline,
            SkillIds = skillIds.Order().ToArray(),
            RecruiterIds = recruiterIds.Order().ToArray(),
        };
    }

    public static string NormalizeReason(string? reason, string field = "reason")
    {
        var normalized = reason?.Trim() ?? string.Empty;
        if (normalized.Length is 0 or > MaxReasonLength)
        {
            throw new ValidationAppException(
                "A reason is required.",
                new Dictionary<string, string[]> { [field] = [$"Enter a reason up to {MaxReasonLength} characters."] },
                "JOB_REASON_REQUIRED");
        }

        return normalized;
    }

    public static void ValidatePublicSort(string? sort, string? direction)
    {
        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? "publishedAtUtc" : sort;
        if (!PublicSortFields.Contains(normalizedSort, StringComparer.Ordinal))
        {
            throw new ValidationAppException(
                "One or more query parameters are invalid.",
                new Dictionary<string, string[]> { ["sort"] = ["Use publishedAtUtc, deadlineUtc or title."] },
                "VALIDATION_FAILED");
        }

        var normalizedDirection = string.IsNullOrWhiteSpace(direction) ? "desc" : direction;
        if (normalizedDirection is not ("asc" or "desc"))
        {
            throw new ValidationAppException(
                "One or more query parameters are invalid.",
                new Dictionary<string, string[]> { ["direction"] = ["Use asc or desc."] },
                "VALIDATION_FAILED");
        }
    }

    /// <summary>
    /// Freezes a self-contained JSON snapshot of the material hiring requirements. Application
    /// submission stores this text alongside the resume snapshot so later job edits never change
    /// requirements for existing applications.
    /// </summary>
    public static string CreateRequirementsSnapshot(
        string title,
        string description,
        long locationId,
        string locationName,
        long workModeId,
        string workModeName,
        int minExperienceMonths,
        int maxExperienceMonths,
        IEnumerable<JobSkillSnapshotItem> skills)
    {
        var snapshot = new JobRequirementsSnapshot(
            Version: 1,
            Title: title,
            Description: description,
            LocationId: locationId,
            LocationName: locationName,
            WorkModeId: workModeId,
            WorkModeName: workModeName,
            MinExperienceMonths: minExperienceMonths,
            MaxExperienceMonths: maxExperienceMonths,
            Skills: skills
                .OrderBy(skill => skill.SkillId)
                .Select(skill => new JobRequirementsSkill(skill.SkillId, skill.Name, skill.Required))
                .ToArray());
        return JsonSerializer.Serialize(snapshot, SnapshotJsonOptions);
    }

    private static void Add(Dictionary<string, string[]> errors, string field, string message) =>
        errors[field] = [message];

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}

public sealed record JobSkillSnapshotItem(long SkillId, string Name, bool Required);

public sealed record JobRequirementsSkill(long SkillId, string Name, bool Required);

public sealed record JobRequirementsSnapshot(
    int Version,
    string Title,
    string Description,
    long LocationId,
    string LocationName,
    long WorkModeId,
    string WorkModeName,
    int MinExperienceMonths,
    int MaxExperienceMonths,
    IReadOnlyList<JobRequirementsSkill> Skills);
