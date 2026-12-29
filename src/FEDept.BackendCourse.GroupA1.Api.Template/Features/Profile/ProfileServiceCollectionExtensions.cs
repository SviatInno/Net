using System.Threading.RateLimiting;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Persistence;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

public static class ProfileServiceCollectionExtensions
{
    public static IServiceCollection AddUserProfile(this IServiceCollection services)
    {
        services.AddOptions<PublicApiOptions>()
            .Configure<IConfiguration>(PublicApiOptions.Bind)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PublicApiOptions>, PublicApiOptionsValidator>();

        services.AddPhotoStorage();
        services.AddSingleton<UserProfileMapper>();
        services.AddScoped<IUserProfileRepository, EfUserProfileRepository>();
        services.AddScoped<ProfileTarget>();
        services.AddScoped<UserProfileService>();

        // Editing
        services.AddScoped<IUserWriteSessions, EfUserWriteSessions>();
        services.AddScoped<ProfileWriteGuard>();
        services.AddScoped<ProfileEditService>();

        // Email change
        services.AddOptions<EmailChangeOptions>()
            .Configure<IConfiguration>(EmailChangeOptions.Bind)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailChangeOptions>, EmailChangeOptionsValidator>();
        services.AddSingleton<EmailChangeSecrets>();
        services.AddSingleton<EmailChangeSendLimiter>();
        services.AddScoped<EmailChangeService>();

        // Photo changes and cleanup
        services.AddSingleton<IPhotoProcessor, SkiaPhotoProcessor>();
        services.AddScoped<IStorageCleanupStore, EfStorageCleanupStore>();
        services.AddScoped<StorageCleanupWorker>();
        services.AddScoped<PhotoEditService>();
        services.AddOptions<StorageCleanupOptions>().Configure<IConfiguration>(StorageCleanupOptions.Bind);
        services.AddHostedService<StorageCleanupHostedService>();

        services.AddHealthChecks()
            .AddCheck<EmailChangeKeyHealthCheck>(EmailChangeKeyHealthCheck.Name, tags: [RbacServiceCollectionExtensions.ReadinessTag]);

        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(ProfileRateLimiting.PolicyName, ProfileRateLimiting.Partition);
            limiter.AddPolicy(ProfileEditEndpoints.WriteRateLimitPolicy, ProfileRateLimiting.WritePartition);
        });
        return services;
    }
}

/// <summary>
/// Per user. Reads, shared by the profile and the photo: 120 a minute for own data, 60 for other users.
/// Changes (PATCH and photo operations): 30 an hour. Runs after authentication and RBAC, so the user is known.
/// </summary>
public static class ProfileRateLimiting
{
    public const string PolicyName = "profile-read";
    public const int SelfPermitLimit = 120;
    public const int ForeignPermitLimit = 60;
    public const int WritesPerHour = 30;

    public static RateLimitPartition<string> WritePartition(HttpContext http) =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.User.GetUserId().ToString(),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = WritesPerHour, Window = TimeSpan.FromHours(1), QueueLimit = 0 });

    public static RateLimitPartition<string> Partition(HttpContext http)
    {
        var actor = http.User.GetUserId();
        var self = http.GetRouteValue("userId") is string userId && ProfileTarget.IsSelf(actor, userId);
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{actor}:{(self ? "self" : "foreign")}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = self ? SelfPermitLimit : ForeignPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
    }
}
