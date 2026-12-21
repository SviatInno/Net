using System.Threading.RateLimiting;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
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

        services.AddRateLimiter(limiter => limiter.AddPolicy(ProfileRateLimiting.PolicyName, ProfileRateLimiting.Partition));
        return services;
    }
}

/// <summary>
/// Per user, shared by the profile and the photo: 120 requests a minute for own data, 60 for other users.
/// Runs after authentication and RBAC, so the user is always known.
/// </summary>
public static class ProfileRateLimiting
{
    public const string PolicyName = "profile-read";
    public const int SelfPermitLimit = 120;
    public const int ForeignPermitLimit = 60;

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
