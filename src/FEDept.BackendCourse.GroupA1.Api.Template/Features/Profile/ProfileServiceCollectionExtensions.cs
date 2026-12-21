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
        return services;
    }
}
