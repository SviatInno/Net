using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary>The safe profile: exactly these seven fields, the same for own, foreign and admin views.</summary>
public sealed record UserProfileResponse(
    Guid Id,
    string Email,
    string? DisplayName,
    string? PhotoUrl,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>The columns a profile read selects.</summary>
public sealed record UserProfileRow(
    Guid Id, string Email, string? DisplayName, string? PhotoKey, UserStatus Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static UserProfileRow From(User user) =>
        new(user.Id, user.Email, user.DisplayName, user.PhotoKey, user.Status, user.CreatedAt, user.UpdatedAt);
}

/// <summary>The columns a photo read selects.</summary>
public sealed record UserPhotoRow(Guid Id, UserStatus Status, string? PhotoKey);

public static class UserPhoto
{
    /// <summary>A photo is shown only when it is set and the user is not being or has been deleted.</summary>
    public static bool IsVisible(UserStatus status, string? photoKey) =>
        photoKey is not null && status is not (UserStatus.Deleting or UserStatus.Deleted);
}

public sealed class UserProfileMapper(IOptions<PublicApiOptions> options)
{
    public UserProfileResponse ToResponse(User user) => ToResponse(UserProfileRow.From(user));

    public UserProfileResponse ToResponse(UserProfileRow row) => new(
        row.Id,
        row.Email,
        row.DisplayName,
        UserPhoto.IsVisible(row.Status, row.PhotoKey) ? PhotoUrl(row.Id) : null,
        UserStatusNames.ToName(row.Status),
        row.CreatedAt.ToUniversalTime(),
        row.UpdatedAt.ToUniversalTime());

    /// <summary>The API operation that serves the photo; the storage key never appears in it.</summary>
    public string PhotoUrl(Guid userId) => $"{options.Value.BaseUrl}/users/{userId}/photo";
}
