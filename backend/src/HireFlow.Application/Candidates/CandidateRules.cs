using System.Text;
using HireFlow.Application.Common.Exceptions;

namespace HireFlow.Application.Candidates;

public sealed record NormalizedCandidateProfile(
    string FullName,
    string? Phone,
    string? Location,
    string? CurrentDesignation,
    int ExperienceMonths,
    decimal? ExpectedSalary,
    string? Currency,
    int? NoticeDays,
    string? PortfolioUrl,
    string? LinkedInUrl,
    IReadOnlyList<CandidateEducationInput> Education,
    IReadOnlyList<CandidateExperienceInput> Experience,
    IReadOnlyList<long> SkillIds);

/// <summary>
/// Pure profile and resume-upload validation for FR-06. All fields are normalized and validated
/// server-side; the API never relies on UI-only checks. Field errors use the camelCase JSON names.
/// </summary>
public static class CandidateProfileRules
{
    public const string ValidationCode = "CANDIDATE_INVALID";
    public const int MaxDocumentBytes = 5 * 1024 * 1024;

    private const int MaxEducation = 20;
    private const int MaxExperience = 30;
    private const int MaxSkills = 50;
    private static readonly DateOnly MinimumEducationYear = new(1950, 1, 1);

    public static NormalizedCandidateProfile NormalizeAndValidate(CandidateProfileContent content, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(content);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var fullName = RequiredText(content.FullName, "fullName", "Enter a full name.", 150, errors);
        var phone = OptionalText(content.Phone, "phone", 40, errors);
        var location = OptionalText(content.Location, "location", 150, errors);
        var currentDesignation = OptionalText(content.CurrentDesignation, "currentDesignation", 150, errors);
        var portfolioUrl = OptionalUrl(content.PortfolioUrl, "portfolioUrl", errors);
        var linkedInUrl = OptionalUrl(content.LinkedInUrl, "linkedinUrl", errors);

        if (content.ExperienceMonths is < 0 or > 720)
        {
            Add(errors, "experienceMonths", "Experience must be between 0 and 720 months.");
        }

        if (content.NoticeDays is < 0 or > 365)
        {
            Add(errors, "noticeDays", "Notice period must be between 0 and 365 days.");
        }

        decimal? expectedSalary = null;
        if (content.ExpectedSalary is < 0 or > 1_000_000_000_000m)
        {
            Add(errors, "expectedSalary", "Expected salary must be a non-negative amount.");
        }
        else if (content.ExpectedSalary.HasValue)
        {
            expectedSalary = decimal.Round(content.ExpectedSalary.Value, 4, MidpointRounding.AwayFromZero);
        }

        string? currency = TrimToNull(content.Currency);
        if (currency is not null)
        {
            currency = currency.ToUpperInvariant();
            if (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z'))
            {
                Add(errors, "currency", "Currency must be a three-letter ISO code.");
                currency = null;
            }
            else if (!expectedSalary.HasValue)
            {
                Add(errors, "currency", "Currency is only allowed when an expected salary is provided.");
            }
        }
        else if (expectedSalary.HasValue)
        {
            Add(errors, "currency", "Currency is required when an expected salary is provided.");
        }

        var education = NormalizeEducation(content.Education, today, errors);
        var experience = NormalizeExperience(content.Experience, today, errors);
        var skillIds = NormalizeSkillIds(content.SkillIds, errors);

        if (errors.Count > 0)
        {
            throw new ValidationAppException(
                "One or more candidate profile fields are invalid.",
                errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal),
                ValidationCode);
        }

        return new NormalizedCandidateProfile(
            fullName!,
            phone,
            location,
            currentDesignation,
            content.ExperienceMonths,
            expectedSalary,
            currency,
            content.NoticeDays,
            portfolioUrl,
            linkedInUrl,
            education,
            experience,
            skillIds);
    }

    /// <summary>Returns a safe display/download name without directory or control characters.</summary>
    public static string SanitizeFileName(string? fileName)
    {
        var raw = string.IsNullOrWhiteSpace(fileName) ? "resume.pdf" : fileName;

        // Treat both slash styles as separators so Windows-style paths are stripped on every host.
        var segments = raw.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var leaf = segments.Length > 0 ? segments[^1] : "resume.pdf";

        var builder = new StringBuilder(leaf.Length);
        foreach (var character in leaf)
        {
            if (char.IsControl(character) || character is '<' or '>' or ':' or '"' or '|' or '?' or '*')
            {
                continue;
            }

            builder.Append(character);
        }

        var safe = builder.ToString().Trim().TrimEnd('.', ' ');
        if (safe.Length == 0 || safe is "." or "..")
        {
            return "resume.pdf";
        }

        if (safe.Length > 255)
        {
            var extension = Path.GetExtension(safe);
            var maxStem = Math.Max(1, 255 - extension.Length);
            safe = safe[..maxStem] + extension;
        }

        return safe;
    }

    public static bool HasPdfSignature(ReadOnlySpan<byte> content) =>
        content.Length >= 5 && content[..5].SequenceEqual("%PDF-"u8);

    public static bool IsPdfContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType.Split(';', 2)[0].Trim();
        return string.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<CandidateEducationInput> NormalizeEducation(
        IReadOnlyList<CandidateEducationInput>? items,
        DateOnly today,
        Dictionary<string, List<string>> errors)
    {
        var source = items ?? [];
        if (source.Count > MaxEducation)
        {
            Add(errors, "education", $"Add at most {MaxEducation} education entries.");
            return [];
        }

        var normalized = new List<CandidateEducationInput>(source.Count);
        for (var index = 0; index < source.Count; index++)
        {
            var item = source[index];
            if (item is null)
            {
                Add(errors, "education", "Education entries cannot be empty.");
                continue;
            }

            var degree = item.Degree?.Trim() ?? string.Empty;
            var institution = item.Institution?.Trim() ?? string.Empty;
            if (degree.Length is 0 or > 150)
            {
                Add(errors, "education", $"Education {index + 1}: enter a degree up to 150 characters.");
            }

            if (institution.Length is 0 or > 150)
            {
                Add(errors, "education", $"Education {index + 1}: enter an institution up to 150 characters.");
            }

            if (item.PassingYear < MinimumEducationYear.Year || item.PassingYear > today.Year + 10)
            {
                Add(errors, "education", $"Education {index + 1}: passing year is out of range.");
            }

            normalized.Add(new CandidateEducationInput(degree, institution, item.PassingYear));
        }

        return normalized;
    }

    private static IReadOnlyList<CandidateExperienceInput> NormalizeExperience(
        IReadOnlyList<CandidateExperienceInput>? items,
        DateOnly today,
        Dictionary<string, List<string>> errors)
    {
        var source = items ?? [];
        if (source.Count > MaxExperience)
        {
            Add(errors, "experience", $"Add at most {MaxExperience} experience entries.");
            return [];
        }

        var normalized = new List<CandidateExperienceInput>(source.Count);
        for (var index = 0; index < source.Count; index++)
        {
            var item = source[index];
            if (item is null)
            {
                Add(errors, "experience", "Experience entries cannot be empty.");
                continue;
            }

            var company = item.Company?.Trim() ?? string.Empty;
            var designation = item.Designation?.Trim() ?? string.Empty;
            if (company.Length is 0 or > 150)
            {
                Add(errors, "experience", $"Experience {index + 1}: enter a company up to 150 characters.");
            }

            if (designation.Length is 0 or > 150)
            {
                Add(errors, "experience", $"Experience {index + 1}: enter a designation up to 150 characters.");
            }

            if (item.StartDate == default)
            {
                Add(errors, "experience", $"Experience {index + 1}: start date is required.");
            }
            else if (item.StartDate > today)
            {
                Add(errors, "experience", $"Experience {index + 1}: start date cannot be in the future.");
            }

            if (item.EndDate is { } endDate)
            {
                if (endDate < item.StartDate)
                {
                    Add(errors, "experience", $"Experience {index + 1}: end date cannot be before the start date.");
                }
                else if (endDate > today)
                {
                    Add(errors, "experience", $"Experience {index + 1}: end date cannot be in the future.");
                }
            }

            normalized.Add(new CandidateExperienceInput(company, designation, item.StartDate, item.EndDate));
        }

        return normalized;
    }

    private static IReadOnlyList<long> NormalizeSkillIds(
        IReadOnlyList<long>? skillIds,
        Dictionary<string, List<string>> errors)
    {
        var source = skillIds ?? [];
        if (source.Count > MaxSkills)
        {
            Add(errors, "skillIds", $"Select at most {MaxSkills} skills.");
        }

        if (source.Any(id => id <= 0))
        {
            Add(errors, "skillIds", "One or more selected skills are invalid.");
        }

        return source.Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
    }

    private static string? RequiredText(
        string? value,
        string field,
        string message,
        int maxLength,
        Dictionary<string, List<string>> errors)
    {
        var normalized = TrimToNull(value);
        if (normalized is null || normalized.Length > maxLength || HasControlCharacters(normalized))
        {
            Add(errors, field, message);
            return null;
        }

        return normalized;
    }

    private static string? OptionalText(
        string? value,
        string field,
        int maxLength,
        Dictionary<string, List<string>> errors)
    {
        var normalized = TrimToNull(value);
        if (normalized is null)
        {
            return null;
        }

        if (normalized.Length > maxLength || HasControlCharacters(normalized))
        {
            Add(errors, field, $"Enter a value up to {maxLength} characters.");
            return null;
        }

        return normalized;
    }

    private static string? OptionalUrl(
        string? value,
        string field,
        Dictionary<string, List<string>> errors)
    {
        var normalized = TrimToNull(value);
        if (normalized is null)
        {
            return null;
        }

        if (normalized.Length > 500
            || HasControlCharacters(normalized)
            || !Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Add(errors, field, "Enter a valid http or https URL up to 500 characters.");
            return null;
        }

        return normalized;
    }

    private static string? TrimToNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static bool HasControlCharacters(string value) =>
        value.Any(char.IsControl);

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            messages = [];
            errors[field] = messages;
        }

        messages.Add(message);
    }
}
