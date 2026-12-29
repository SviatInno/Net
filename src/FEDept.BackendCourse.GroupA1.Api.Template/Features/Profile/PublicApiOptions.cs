using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary><c>PUBLIC_API_BASE_URL</c>: the HTTPS address clients use to reach this API.</summary>
public sealed class PublicApiOptions
{
    public const string BaseUrlKey = "PUBLIC_API_BASE_URL";

    /// <summary>Without a trailing slash, e.g. <c>https://api.example.com</c> or <c>https://example.com/api</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    internal static void Bind(PublicApiOptions options, IConfiguration configuration) =>
        options.BaseUrl = (configuration[BaseUrlKey] ?? string.Empty).Trim().TrimEnd('/');
}

internal sealed class PublicApiOptionsValidator : IValidateOptions<PublicApiOptions>
{
    public ValidateOptionsResult Validate(string? name, PublicApiOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{PublicApiOptions.BaseUrlKey} must be an absolute https URL without user info, query or fragment.");
}
