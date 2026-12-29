using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;

/// <summary>A validated, normalized PATCH body: one to three of the allowed fields.</summary>
public sealed record ProfilePatch(bool HasDisplayName, string? DisplayName, string? Email, UserStatus? Status)
{
    public const string DisplayNameField = "displayName";
    public const string EmailField = "email";
    public const string StatusField = "status";
    public const int MaxBodyBytes = 16 * 1024;

    /// <summary>Email and status are administrative fields even for one's own profile.</summary>
    public bool NeedsUpdateAny => Email is not null || Status is not null;

    public IReadOnlyList<string> FieldNames =>
    [
        .. HasDisplayName ? [DisplayNameField] : Array.Empty<string>(),
        .. Email is not null ? [EmailField] : Array.Empty<string>(),
        .. Status is not null ? [StatusField] : Array.Empty<string>(),
    ];

    /// <summary>Strict parsing: a JSON object without unknown, repeated or null-for-required fields.</summary>
    public static ApiResult<ProfilePatch> Parse(ReadOnlySpan<byte> json)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hasDisplayName = false;
        string? displayName = null, email = null;
        UserStatus? status = null;
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return InvalidBody();
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                reader.Read();
                if (!seen.Add(name))
                {
                    errors[name] = ["The field is repeated."];
                    reader.Skip();
                    continue;
                }

                switch (name)
                {
                    case DisplayNameField:
                        hasDisplayName = true;
                        if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.Null)
                            || !UserDisplayName.TryNormalize(reader.GetString(), out displayName))
                        {
                            errors[name] = [UserDisplayName.Error];
                        }

                        break;
                    case EmailField:
                        var rawEmail = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                        if (UserEmail.Validate(rawEmail) is { } emailError)
                        {
                            errors[name] = [emailError];
                        }
                        else
                        {
                            email = UserEmail.Normalize(rawEmail!);
                        }

                        break;
                    case StatusField:
                        status = reader.TokenType == JsonTokenType.String ? reader.GetString() switch
                        {
                            "active" => UserStatus.Active,
                            "blocked" => UserStatus.Blocked,
                            _ => null,
                        } : null;
                        if (status is null)
                        {
                            errors[name] = ["Status must be active or blocked."];
                        }

                        break;
                    default:
                        errors[name] = ["The field cannot be changed."];
                        break;
                }

                // A value of the wrong type may be an object or array: step over it.
                reader.Skip();
            }

            if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
            {
                return InvalidBody();
            }
        }
        catch (JsonException)
        {
            return InvalidBody();
        }

        if (seen.Count == 0)
        {
            errors["body"] = ["Send at least one of displayName, email, status."];
        }

        return errors.Count > 0 ? ApiProblem.Validation(errors) : new ProfilePatch(hasDisplayName, displayName, email, status);
    }

    private static ApiProblem InvalidBody() => ApiProblem.Validation("body", "The body must be a JSON object.");
}
