using System.Globalization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Requisitions;

namespace HireFlow.Application.Requisitions;

/// <summary>
/// Pure requisition input rules shared by commands and unit tests: positive vacancy count,
/// ordered experience and salary ranges, ISO 4217 currency, known priority, bounded reason and
/// an expected joining date. Master activity is validated by the persistence service.
/// </summary>
public static class RequisitionRules
{
    public const int MaxReasonLength = 1000;

    private static readonly Lazy<HashSet<string>> IsoCurrencies = new(() =>
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture =>
            {
                try
                {
                    return new RegionInfo(culture.Name).ISOCurrencySymbol;
                }
                catch (ArgumentException)
                {
                    return string.Empty;
                }
            })
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .ToHashSet(StringComparer.Ordinal));

    public static bool IsValidCurrency(string code) => IsoCurrencies.Value.Contains(code);

    public static RequisitionContent NormalizeAndValidate(RequisitionContent content)
    {
        var errors = new Dictionary<string, string[]>();
        var currency = content.Currency?.Trim().ToUpperInvariant() ?? string.Empty;
        var priority = content.Priority?.Trim() ?? string.Empty;
        var reason = content.Reason?.Trim() ?? string.Empty;

        if (content.DepartmentId <= 0)
        {
            Add(errors, "departmentId", "Select an active department.");
        }

        if (content.DesignationId <= 0)
        {
            Add(errors, "designationId", "Select an active designation.");
        }

        if (content.EmploymentTypeId <= 0)
        {
            Add(errors, "employmentTypeId", "Select an active employment type.");
        }

        if (content.VacancyCount <= 0)
        {
            Add(errors, "vacancyCount", "Vacancy count must be greater than zero.");
        }

        if (content.MinExperienceMonths < 0)
        {
            Add(errors, "minExperienceMonths", "Minimum experience cannot be negative.");
        }

        if (content.MaxExperienceMonths < content.MinExperienceMonths)
        {
            Add(errors, "maxExperienceMonths", "Maximum experience must be greater than or equal to minimum experience.");
        }

        if (content.SalaryMin < 0)
        {
            Add(errors, "salaryMin", "Minimum salary cannot be negative.");
        }

        if (content.SalaryMax <= 0 || content.SalaryMax < content.SalaryMin)
        {
            Add(errors, "salaryMax", "Maximum salary must be positive and greater than or equal to minimum salary.");
        }

        if (currency.Length != 3 || !IsValidCurrency(currency))
        {
            Add(errors, "currency", "Enter a valid three-letter ISO 4217 currency code.");
        }

        if (!RequisitionPriorities.IsKnown(priority))
        {
            Add(errors, "priority", "Choose Low, Medium, High or Urgent priority.");
        }

        if (reason.Length is 0 or > MaxReasonLength)
        {
            Add(errors, "reason", $"Enter a justification up to {MaxReasonLength} characters.");
        }

        if (content.ExpectedJoiningDate == default)
        {
            Add(errors, "expectedJoiningDate", "Enter an expected joining date.");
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

        if (errors.Count > 0)
        {
            throw new ValidationAppException(
                "One or more requisition fields are invalid.", errors, "REQUISITION_INVALID");
        }

        return content with
        {
            Currency = currency,
            Priority = priority,
            Reason = reason,
            SkillIds = skillIds.Order().ToArray(),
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
                "REQUISITION_REASON_REQUIRED");
        }

        return normalized;
    }

    public static string? NormalizeComment(string? comment)
    {
        var normalized = comment?.Trim() ?? string.Empty;
        if (normalized.Length > MaxReasonLength)
        {
            throw new ValidationAppException(
                "The comment is too long.",
                new Dictionary<string, string[]> { ["comment"] = [$"Enter a comment up to {MaxReasonLength} characters."] });
        }

        return normalized.Length == 0 ? null : normalized;
    }

    private static void Add(Dictionary<string, string[]> errors, string field, string message) =>
        errors[field] = [message];
}
