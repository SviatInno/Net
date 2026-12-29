using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class PublicApiOptionsTests
{
    private static string? Validate(string? value)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PublicApiOptions.BaseUrlKey] = value })
            .Build());
        services.AddUserProfile();
        using var provider = services.BuildServiceProvider();
        try
        {
            _ = provider.GetRequiredService<IOptions<PublicApiOptions>>().Value;
            return null;
        }
        catch (OptionsValidationException exception)
        {
            return exception.Message;
        }
    }

    [Theory]
    [InlineData("https://api.example.com")]
    [InlineData("https://example.com/api/")]
    [InlineData(" https://localhost:7135 ")]
    public void HttpsUrls_AreAccepted(string value) => Assert.Null(Validate(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://api.example.com")]
    [InlineData("api.example.com")]
    [InlineData("https://user:pass@api.example.com")]
    [InlineData("https://api.example.com/?x=1")]
    [InlineData("https://api.example.com/#x")]
    public void OtherValues_AreRejected_WithoutEchoingThem(string? value)
    {
        var error = Validate(value);

        Assert.NotNull(error);
        Assert.Contains(PublicApiOptions.BaseUrlKey, error);
        if (!string.IsNullOrEmpty(value))
        {
            Assert.DoesNotContain(value.Trim(), error);
        }
    }
}

public sealed class UserProfileMapperTests
{
    private static readonly UserProfileMapper Mapper = new(Options.Create(new PublicApiOptions { BaseUrl = "https://api.example.com/v1" }));

    private static UserProfileRow Row(UserStatus status, string? photoKey) => new(
        Guid.Parse("01a278e1-5ffa-7eaf-a00a-bc625fbb06a5"),
        "ann@example.com",
        "Ann",
        photoKey,
        status,
        new DateTimeOffset(2026, 12, 21, 13, 0, 0, TimeSpan.FromHours(3)),
        new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Profile_HasPhotoUrlOfTheApi_AndUtcDates()
    {
        var profile = Mapper.ToResponse(Row(UserStatus.Active, "users/key.webp"));

        Assert.Equal("https://api.example.com/v1/users/01a278e1-5ffa-7eaf-a00a-bc625fbb06a5/photo", profile.PhotoUrl);
        Assert.Equal("active", profile.Status);
        Assert.Equal(TimeSpan.Zero, profile.CreatedAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero), profile.CreatedAt);
    }

    [Theory]
    [InlineData(UserStatus.Active, null, false)]
    [InlineData(UserStatus.Pending, "k", true)]
    [InlineData(UserStatus.Blocked, "k", true)]
    [InlineData(UserStatus.Deleting, "k", false)]
    [InlineData(UserStatus.Deleted, "k", false)]
    public void PhotoUrl_OnlyForAVisiblePhoto(UserStatus status, string? photoKey, bool shown) =>
        Assert.Equal(shown, Mapper.ToResponse(Row(status, photoKey)).PhotoUrl is not null);
}

public sealed class ProfileTargetTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("A_b-9", true)]
    [InlineData("", false)]
    [InlineData("a.b", false)]
    [InlineData("a b", false)]
    [InlineData("ж", false)]
    [InlineData(null, false)]
    public void Format(string? userId, bool valid) => Assert.Equal(valid, ProfileTarget.IsValidFormat(userId));

    [Fact]
    public void Format_AllowsAtMost128Characters()
    {
        Assert.True(ProfileTarget.IsValidFormat(new string('a', 128)));
        Assert.False(ProfileTarget.IsValidFormat(new string('a', 129)));
    }

    [Fact]
    public void Self_IsAnExactMatch_AndOnlyTheCanonicalIdIsLookedUp()
    {
        var id = Guid.NewGuid();

        Assert.True(ProfileTarget.IsSelf(id, id.ToString()));
        Assert.False(ProfileTarget.IsSelf(id, id.ToString().ToUpperInvariant()));
        Assert.True(ProfileTarget.TryParseUserId(id.ToString(), out _));
        Assert.False(ProfileTarget.TryParseUserId(id.ToString("N"), out _));
        Assert.False(ProfileTarget.TryParseUserId(id.ToString().ToUpperInvariant(), out _));
    }
}
