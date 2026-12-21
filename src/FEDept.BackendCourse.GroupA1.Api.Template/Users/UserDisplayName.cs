using System.Text;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Users;

/// <summary>
/// The display name rule, shared by every write: trimmed, NFC, 1 to 80 code points, no control
/// characters (U+0000–U+001F, U+007F–U+009F). <c>null</c> clears the name.
/// </summary>
public static class UserDisplayName
{
    public const int MaxLength = 80;

    public const string Error = "Display name must be 1 to 80 characters without control characters.";

    /// <returns><c>false</c> when the value is invalid; otherwise the value to store (possibly <c>null</c>).</returns>
    public static bool TryNormalize(string? value, out string? displayName)
    {
        displayName = null;
        if (value is null)
        {
            return true;
        }

        var normalized = value.Trim();
        if (!IsWellFormed(normalized))
        {
            return false;
        }

        normalized = normalized.Normalize(NormalizationForm.FormC);
        var length = 0;
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (rune.Value is <= 0x1F or (>= 0x7F and <= 0x9F))
            {
                return false;
            }

            length++;
        }

        if (length is < 1 or > MaxLength)
        {
            return false;
        }

        displayName = normalized;
        return true;
    }

    /// <summary>No lone surrogates: such a string is not valid Unicode text.</summary>
    private static bool IsWellFormed(string value)
    {
        var span = value.AsSpan();
        while (!span.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(span, out _, out var consumed) != System.Buffers.OperationStatus.Done)
            {
                return false;
            }

            span = span[consumed..];
        }

        return true;
    }
}
