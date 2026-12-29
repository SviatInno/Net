using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public enum PhotoStorageProvider
{
    S3,
    Local,
}

/// <summary>
/// Flat configuration keys (environment variables of the same name). S3 credentials are optional:
/// without them the default AWS credential chain is used.
/// </summary>
public sealed class PhotoStorageOptions
{
    public const string ProviderKey = "PHOTO_STORAGE";
    public const string LocalPathKey = "PHOTO_STORAGE_LOCAL_PATH";
    public const string BucketKey = "PHOTO_S3_BUCKET";
    public const string ServiceUrlKey = "PHOTO_S3_SERVICE_URL";
    public const string RegionKey = "PHOTO_S3_REGION";
    public const string AccessKeyKey = "PHOTO_S3_ACCESS_KEY";
    public const string SecretKeyKey = "PHOTO_S3_SECRET_KEY";
    public const string ForcePathStyleKey = "PHOTO_S3_FORCE_PATH_STYLE";

    public PhotoStorageProvider? Provider { get; set; }

    public string? LocalPath { get; set; }

    public string? Bucket { get; set; }

    public Uri? ServiceUrl { get; set; }

    public string? Region { get; set; }

    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }

    public bool ForcePathStyle { get; set; }

    internal List<string> BindErrors { get; } = [];

    internal static void Bind(PhotoStorageOptions options, IConfiguration configuration)
    {
        switch (Value(configuration, ProviderKey)?.ToLowerInvariant())
        {
            case "s3":
                options.Provider = PhotoStorageProvider.S3;
                break;
            case "local":
                options.Provider = PhotoStorageProvider.Local;
                break;
            case null:
                break;
            default:
                options.BindErrors.Add($"{ProviderKey} must be 's3' or 'local'.");
                break;
        }

        options.LocalPath = Value(configuration, LocalPathKey);
        options.Bucket = Value(configuration, BucketKey);
        options.Region = Value(configuration, RegionKey);
        options.AccessKey = Value(configuration, AccessKeyKey);
        options.SecretKey = Value(configuration, SecretKeyKey);

        if (Value(configuration, ServiceUrlKey) is { } url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                options.ServiceUrl = uri;
            }
            else
            {
                options.BindErrors.Add($"{ServiceUrlKey} must be an absolute http(s) URL.");
            }
        }

        if (Value(configuration, ForcePathStyleKey) is { } forcePathStyle)
        {
            if (bool.TryParse(forcePathStyle, out var value))
            {
                options.ForcePathStyle = value;
            }
            else
            {
                options.BindErrors.Add($"{ForcePathStyleKey} must be true or false.");
            }
        }
    }

    private static string? Value(IConfiguration configuration, string key) =>
        configuration[key] is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}

internal sealed class PhotoStorageOptionsValidator(IHostEnvironment environment) : IValidateOptions<PhotoStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, PhotoStorageOptions options)
    {
        var errors = new List<string>(options.BindErrors);
        switch (options.Provider)
        {
            case null when errors.Count == 0:
                errors.Add($"{PhotoStorageOptions.ProviderKey} is required: 's3' or 'local'.");
                break;
            case PhotoStorageProvider.Local:
                // A local folder is not shared between instances and does not survive a redeploy.
                if (!environment.IsDevelopment())
                {
                    errors.Add($"{PhotoStorageOptions.ProviderKey}=local is allowed only in Development.");
                }

                if (options.LocalPath is null)
                {
                    errors.Add($"{PhotoStorageOptions.LocalPathKey} is required for local photo storage.");
                }

                break;
            case PhotoStorageProvider.S3:
                if (options.Bucket is null)
                {
                    errors.Add($"{PhotoStorageOptions.BucketKey} is required for S3 photo storage.");
                }

                if (options.ServiceUrl is null && options.Region is null)
                {
                    errors.Add($"{PhotoStorageOptions.RegionKey} or {PhotoStorageOptions.ServiceUrlKey} is required for S3 photo storage.");
                }

                if ((options.AccessKey is null) != (options.SecretKey is null))
                {
                    errors.Add($"{PhotoStorageOptions.AccessKeyKey} and {PhotoStorageOptions.SecretKeyKey} must be set together.");
                }

                break;
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
