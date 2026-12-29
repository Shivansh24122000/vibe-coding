using System.Net.Mail;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;

namespace HireFlow.Application.Admin;

/// <summary>
/// Pure staff-administration validation rules shared by commands and unit tests. Internal accounts
/// may hold one or more internal roles; the Candidate role is never assignable through admin APIs.
/// </summary>
public static class StaffAdministration
{
    private static readonly HashSet<string> InternalRoles = AppRoles.All
        .Where(role => !string.Equals(role, AppRoles.Candidate, StringComparison.Ordinal))
        .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyList<string> NormalizeInternalRoles(IEnumerable<string>? roles)
    {
        var supplied = roles?
            .Select(role => role?.Trim() ?? string.Empty)
            .Where(role => role.Length > 0)
            .ToArray() ?? [];

        if (supplied.Length == 0)
        {
            throw Validation("roles", "Assign at least one internal role.");
        }

        if (supplied.Any(role => !InternalRoles.Contains(role)))
        {
            throw Validation("roles", "One or more roles are invalid for an internal account.");
        }

        return supplied
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public static (string FullName, string EmployeeCode) NormalizeProfile(string? fullName, string? employeeCode)
    {
        var normalizedName = fullName?.Trim() ?? string.Empty;
        if (normalizedName.Length is 0 or > 150)
        {
            throw Validation("fullName", "Enter a full name up to 150 characters.");
        }

        var normalizedCode = employeeCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedCode.Length is 0 or > 40
            || normalizedCode.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')))
        {
            throw Validation("employeeCode", "Enter an employee code using letters, digits, dots, hyphens or underscores.");
        }

        return (normalizedName, normalizedCode);
    }

    public static string NormalizeEmail(string? email)
    {
        var normalized = email?.Trim() ?? string.Empty;
        if (normalized.Length is 0 or > 254
            || !MailAddress.TryCreate(normalized, out var parsed)
            || !string.Equals(parsed.Address, normalized, StringComparison.Ordinal))
        {
            throw Validation("email", "Enter a valid email address.");
        }

        return normalized;
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(
            errors: new Dictionary<string, string[]> { [field] = [message] });
}
