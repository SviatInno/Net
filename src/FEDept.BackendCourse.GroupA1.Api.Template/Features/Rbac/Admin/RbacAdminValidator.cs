using System.Text.RegularExpressions;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

/// <summary>
/// Normalization and validation of admin input. Names (roles, permissions, actions) are trimmed and
/// lower-cased, then must match <c>^[a-z][a-z0-9._-]{0,63}$</c>. Descriptions are trimmed, at most
/// 500 characters, empty becomes <c>null</c>. Errors are collected per field.
/// </summary>
internal sealed partial class RbacAdminValidator
{
    public const int MaxActions = 64;

    private readonly Dictionary<string, string[]> _errors = new(StringComparer.Ordinal);

    public bool IsValid => _errors.Count == 0;

    public RbacAdminError Error => RbacAdminError.Validation(_errors);

    public Guid Id(string field, string? value)
    {
        if (Guid.TryParse(value, out var id) && id != Guid.Empty)
        {
            return id;
        }

        Add(field, "Must be an identifier (UUID).");
        return Guid.Empty;
    }

    public string Name(string field, string? value)
    {
        if (NormalizeName(value) is { } name)
        {
            return name;
        }

        Add(field, "Required: 1 to 64 characters, a lower-case letter first, then a-z, 0-9, '.', '_' or '-'.");
        return string.Empty;
    }

    public string? Description(string field, string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.EnumerateRunes().Count() > RbacModelConfiguration.DescriptionMaxLength)
        {
            Add(field, $"At most {RbacModelConfiguration.DescriptionMaxLength} characters.");
        }

        return trimmed;
    }

    /// <summary>Normalized, unique action names in request order. Duplicates after normalization are an error.</summary>
    public List<string> Actions(string field, string?[]? values, bool required)
    {
        var result = new List<string>();
        if (values is null || values.Length == 0)
        {
            if (required)
            {
                Add(field, $"Required: 1 to {MaxActions} actions.");
            }

            return result;
        }

        if (values.Length > MaxActions)
        {
            Add(field, $"At most {MaxActions} actions.");
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (NormalizeName(value) is not { } action)
            {
                Add(field, $"Action '{value}' is not a valid name.");
            }
            else if (!seen.Add(action))
            {
                Add(field, $"Action '{action}' is repeated.");
            }
            else
            {
                result.Add(action);
            }
        }

        return result;
    }

    /// <summary>Unique ids in request order. A missing array is an error; an empty one is allowed.</summary>
    public List<Guid> Ids(string field, string?[]? values)
    {
        var result = new List<Guid>();
        if (values is null)
        {
            Add(field, "Required: an array of identifiers (may be empty).");
            return result;
        }

        var seen = new HashSet<Guid>();
        foreach (var value in values)
        {
            if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
            {
                Add(field, "Every element must be an identifier (UUID).");
            }
            else if (!seen.Add(id))
            {
                Add(field, $"Identifier '{id}' is repeated.");
            }
            else
            {
                result.Add(id);
            }
        }

        return result;
    }

    public void Add(string field, string message) =>
        _errors[field] = _errors.TryGetValue(field, out var existing) ? [.. existing, message] : [message];

    private static string? NormalizeName(string? value)
    {
        var name = value?.Trim().ToLowerInvariant();
        return name is not null && NameRegex().IsMatch(name) ? name : null;
    }

    [GeneratedRegex(RbacModelConfiguration.NamePattern)]
    private static partial Regex NameRegex();
}
