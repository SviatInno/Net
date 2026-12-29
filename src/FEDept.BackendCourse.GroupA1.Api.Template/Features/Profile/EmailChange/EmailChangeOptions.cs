using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

/// <summary>
/// Email change settings. Method and link URL are validated at startup. The HMAC key is checked by
/// readiness instead (see <see cref="EmailChangeSecrets"/>): without a usable key the instance is
/// not ready and the email change operations answer 503.
/// </summary>
public sealed class EmailChangeOptions
{
    public const string MethodKey = "EMAIL_CHANGE_METHOD";
    public const string HmacKeyKey = "EMAIL_CHANGE_HMAC_KEY";
    public const string MagicLinkUrlKey = "EMAIL_CHANGE_MAGIC_LINK_URL";

    public LoginChallengeMethod Method { get; set; } = LoginChallengeMethod.Otp;

    /// <summary>Decoded key; empty when missing or not base64.</summary>
    public byte[] HmacKey { get; set; } = [];

    /// <summary>Frontend page that reads <c>#token=...</c> and POSTs it with the session cookie.</summary>
    public string MagicLinkUrl { get; set; } = string.Empty;

    internal List<string> BindingErrors { get; } = [];

    internal static void Bind(EmailChangeOptions options, IConfiguration configuration)
    {
        var method = configuration[MethodKey];
        if (!string.IsNullOrWhiteSpace(method))
        {
            if (LoginChallengeMethods.TryParse(method.Trim(), out var value))
            {
                options.Method = value;
            }
            else
            {
                options.BindingErrors.Add($"{MethodKey} must be otp or magic_link.");
            }
        }

        var key = configuration[HmacKeyKey]?.Trim() ?? string.Empty;
        var buffer = new byte[key.Length];
        options.HmacKey = Convert.TryFromBase64String(key, buffer, out var written) ? buffer[..written] : [];

        options.MagicLinkUrl = configuration[MagicLinkUrlKey]?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(options.MagicLinkUrl, UriKind.Absolute, out var url)
            || url.Scheme is not ("https" or "http")
            || url.Fragment.Length > 0)
        {
            options.BindingErrors.Add($"{MagicLinkUrlKey} must be an absolute http(s) URL without a fragment.");
        }
    }
}

internal sealed class EmailChangeOptionsValidator : IValidateOptions<EmailChangeOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailChangeOptions options) =>
        options.BindingErrors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(options.BindingErrors);
}
