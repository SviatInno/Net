using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public static class PhotoStorageServiceCollectionExtensions
{
    public static IServiceCollection AddPhotoStorage(this IServiceCollection services)
    {
        services.AddOptions<PhotoStorageOptions>()
            .Configure<IConfiguration>(PhotoStorageOptions.Bind)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PhotoStorageOptions>, PhotoStorageOptionsValidator>();

        services.AddSingleton<IPhotoStorage>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<PhotoStorageOptions>>().Value;
            return options.Provider switch
            {
                PhotoStorageProvider.Local => new LocalPhotoStorage(
                    Path.Combine(provider.GetRequiredService<IHostEnvironment>().ContentRootPath, options.LocalPath!)),
                _ => new S3PhotoStorage(CreateS3Client(options), options.Bucket!, provider.GetRequiredService<ILogger<S3PhotoStorage>>()),
            };
        });

        return services;
    }

    public static AmazonS3Client CreateS3Client(PhotoStorageOptions options)
    {
        var config = new AmazonS3Config
        {
            ForcePathStyle = options.ForcePathStyle,
            Timeout = TimeSpan.FromSeconds(10),
            MaxErrorRetry = 2,
        };
        if (options.ServiceUrl is { } serviceUrl)
        {
            config.ServiceURL = serviceUrl.ToString();
            config.AuthenticationRegion = options.Region ?? "us-east-1";
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
        }

        return options.AccessKey is { } accessKey
            ? new AmazonS3Client(new BasicAWSCredentials(accessKey, options.SecretKey), config)
            : new AmazonS3Client(config);
    }
}
