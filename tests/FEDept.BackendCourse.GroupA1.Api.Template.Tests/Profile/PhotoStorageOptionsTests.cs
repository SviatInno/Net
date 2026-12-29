using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class PhotoStorageOptionsTests
{
    private static ServiceProvider Build(string environment, Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(environment, Path.GetTempPath()));
        services.AddLogging();
        services.AddPhotoStorage();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Local_InDevelopment_UsesTheFolder()
    {
        var folder = "photos-" + Guid.NewGuid().ToString("N");
        using var provider = Build(Environments.Development, new()
        {
            [PhotoStorageOptions.ProviderKey] = "local",
            [PhotoStorageOptions.LocalPathKey] = folder,
        });

        Assert.IsType<LocalPhotoStorage>(provider.GetRequiredService<IPhotoStorage>());
        Assert.True(Directory.Exists(Path.Combine(Path.GetTempPath(), folder)));
        Directory.Delete(Path.Combine(Path.GetTempPath(), folder));
    }

    [Fact]
    public void S3_WithBucketAndRegion_UsesS3()
    {
        using var provider = Build(Environments.Production, new()
        {
            [PhotoStorageOptions.ProviderKey] = "S3",
            [PhotoStorageOptions.BucketKey] = "photos",
            [PhotoStorageOptions.RegionKey] = "eu-central-1",
        });

        Assert.IsType<S3PhotoStorage>(provider.GetRequiredService<IPhotoStorage>());
    }

    public static TheoryData<string, Dictionary<string, string?>, string> InvalidSettings => new()
    {
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "local", [PhotoStorageOptions.LocalPathKey] = "x" }, "allowed only in Development" },
        { Environments.Development, new() { [PhotoStorageOptions.ProviderKey] = "local" }, PhotoStorageOptions.LocalPathKey },
        { Environments.Production, new(), "is required" },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "ftp" }, "must be 's3' or 'local'" },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "s3", [PhotoStorageOptions.RegionKey] = "eu-central-1" }, PhotoStorageOptions.BucketKey },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "s3", [PhotoStorageOptions.BucketKey] = "b" }, PhotoStorageOptions.RegionKey },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "s3", [PhotoStorageOptions.BucketKey] = "b", [PhotoStorageOptions.ServiceUrlKey] = "not a url" }, PhotoStorageOptions.ServiceUrlKey },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "s3", [PhotoStorageOptions.BucketKey] = "b", [PhotoStorageOptions.RegionKey] = "r", [PhotoStorageOptions.AccessKeyKey] = "k" }, "must be set together" },
        { Environments.Production, new() { [PhotoStorageOptions.ProviderKey] = "s3", [PhotoStorageOptions.BucketKey] = "b", [PhotoStorageOptions.RegionKey] = "r", [PhotoStorageOptions.ForcePathStyleKey] = "yes" }, PhotoStorageOptions.ForcePathStyleKey },
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public void InvalidSettings_FailValidation(string environment, Dictionary<string, string?> settings, string message)
    {
        using var provider = Build(environment, settings);

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PhotoStorageOptions>>().Value);
        Assert.Contains(exception.Failures, f => f.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Errors_DoNotContainSecretValues()
    {
        using var provider = Build(Environments.Production, new()
        {
            [PhotoStorageOptions.ProviderKey] = "s3",
            [PhotoStorageOptions.BucketKey] = "b",
            [PhotoStorageOptions.RegionKey] = "r",
            [PhotoStorageOptions.SecretKeyKey] = "very-secret-value",
        });

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PhotoStorageOptions>>().Value);
        Assert.DoesNotContain("very-secret-value", exception.Message, StringComparison.Ordinal);
    }

    private sealed class TestEnvironment(string name, string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
