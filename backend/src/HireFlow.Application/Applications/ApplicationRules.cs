using System.Text.Json;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Applications;

namespace HireFlow.Application.Applications;

public sealed record ApplicationEducationSnapshot(string Degree, string Institution, int PassingYear);

public sealed record ApplicationExperienceSnapshot(
    string Company,
    string Designation,
    DateOnly StartDate,
    DateOnly? EndDate);

public sealed record ApplicationSkillSnapshot(long SkillId, string Name);

/// <summary>
/// Immutable v1 profile snapshot captured at application submission. Deliberately excludes
/// salary expectations and unrelated account data; structured fields are copied at submission so
/// later profile edits never change an existing application.
/// </summary>
public sealed record ApplicationProfileSnapshot(
    int Version,
    string FullName,
    string? Phone,
    string? Location,
    string? CurrentDesignation,
    int ExperienceMonths,
    int? NoticeDays,
    string? PortfolioUrl,
    string? LinkedInUrl,
    IReadOnlyList<ApplicationEducationSnapshot> Education,
    IReadOnlyList<ApplicationExperienceSnapshot> Experience,
    IReadOnlyList<ApplicationSkillSnapshot> Skills);

/// <summary>
/// Pure application input and snapshot rules shared by commands, queries and unit tests.
/// </summary>
public static class ApplicationRules
{
    public const string ValidationCode = "APPLICATION_INVALID";
    public const string ReasonRequiredCode = "APPLICATION_REASON_REQUIRED";
    public const string NoteValidationCode = "APPLICATION_NOTE_INVALID";
    public const int MaxReasonLength = 1000;
    public const int MaxNoteLength = 4000;

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] ListSortFields =
        ["applicationNo", "status", "appliedAtUtc", "updatedAtUtc"];
    private static readonly string[] CandidateSortFields = ["applicationNo", "appliedAtUtc"];

    public static ApplyCommand NormalizeApply(ApplyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (command.ResumeDocumentId <= 0)
        {
            errors["resumeDocumentId"] = ["Select a ready resume."];
        }

        var source = NormalizeSource(command.Source);
        if (source is null)
        {
            errors["source"] = [$"Use one of: {string.Join(", ", ApplicationSources.All)}."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationAppException("One or more application fields are invalid.", errors, ValidationCode);
        }

        return new ApplyCommand(command.ResumeDocumentId, source!);
    }

    public static string? NormalizeSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return ApplicationSources.CareerPortal;
        }

        var normalized = source.Trim();
        return ApplicationSources.IsKnown(normalized) ? normalized : null;
    }

    public static string? NormalizeOptionalReason(string? reason, string field = "reason")
    {
        var normalized = reason?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > MaxReasonLength || HasDisallowedControlCharacters(normalized))
        {
            throw new ValidationAppException(
                "One or more application fields are invalid.",
                new Dictionary<string, string[]>
                {
                    [field] = [$"Enter a reason up to {MaxReasonLength} characters."],
                },
                ValidationCode);
        }

        return normalized;
    }

    public static string NormalizeRequiredReason(string? reason, string field = "reason")
    {
        var normalized = reason?.Trim();
        if (string.IsNullOrEmpty(normalized)
            || normalized.Length > MaxReasonLength
            || HasDisallowedControlCharacters(normalized))
        {
            throw new ValidationAppException(
                "A reason is required.",
                new Dictionary<string, string[]>
                {
                    [field] = [$"Enter a reason up to {MaxReasonLength} characters."],
                },
                ReasonRequiredCode);
        }

        return normalized;
    }

    public static string NormalizeNoteBody(string? body)
    {
        var normalized = body?.Trim() ?? string.Empty;
        if (normalized.Length is 0 or > MaxNoteLength || HasDisallowedControlCharacters(normalized))
        {
            throw new ValidationAppException(
                "Note body is invalid.",
                new Dictionary<string, string[]>
                {
                    ["body"] = [$"Enter a note up to {MaxNoteLength} characters."],
                },
                NoteValidationCode);
        }

        return normalized;
    }

    public static string CreateProfileSnapshot(ApplicationProfileSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, SnapshotJsonOptions);
    }

    public static ApplicationProfileSnapshot DeserializeProfileSnapshot(string json) =>
        JsonSerializer.Deserialize<ApplicationProfileSnapshot>(json, SnapshotJsonOptions)
        ?? throw new InvalidOperationException("The stored profile snapshot is invalid.");

    public static JobRequirementsSnapshot DeserializeJobRequirementsSnapshot(string json) =>
        JsonSerializer.Deserialize<JobRequirementsSnapshot>(json, SnapshotJsonOptions)
        ?? throw new InvalidOperationException("The stored job requirements snapshot is invalid.");

    public static void ValidateListSort(string? sort, string? direction)
    {
        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? "appliedAtUtc" : sort;
        if (!ListSortFields.Contains(normalizedSort, StringComparer.Ordinal))
        {
            throw Invalid("sort", "Use applicationNo, status, appliedAtUtc or updatedAtUtc.");
        }

        ValidateDirection(direction);
    }

    public static void ValidateCandidateSort(string? sort, string? direction)
    {
        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? "appliedAtUtc" : sort;
        if (!CandidateSortFields.Contains(normalizedSort, StringComparer.Ordinal))
        {
            throw Invalid("sort", "Use applicationNo or appliedAtUtc.");
        }

        ValidateDirection(direction);
    }

    private static void ValidateDirection(string? direction)
    {
        var normalizedDirection = string.IsNullOrWhiteSpace(direction) ? "desc" : direction;
        if (normalizedDirection is not ("asc" or "desc"))
        {
            throw Invalid("direction", "Use asc or desc.");
        }
    }

    private static bool HasDisallowedControlCharacters(string value) =>
        value.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t'));

    private static ValidationAppException Invalid(string field, string message) =>
        new("One or more query parameters are invalid.",
            new Dictionary<string, string[]> { [field] = [message] }, "VALIDATION_FAILED");
}
