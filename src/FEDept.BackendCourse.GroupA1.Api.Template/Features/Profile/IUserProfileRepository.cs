using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary>Read-only projections: a profile read never loads or changes the whole user row.</summary>
public interface IUserProfileRepository
{
    Task<UserProfileRow?> FindProfileAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserPhotoRow?> FindPhotoAsync(Guid userId, CancellationToken cancellationToken);
}

internal sealed class EfUserProfileRepository(AppDbContext db) : IUserProfileRepository
{
    public Task<UserProfileRow?> FindProfileAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserProfileRow(u.Id, u.Email, u.DisplayName, u.PhotoKey, u.Status, u.CreatedAt, u.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<UserPhotoRow?> FindPhotoAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserPhotoRow(u.Id, u.Status, u.PhotoKey))
            .SingleOrDefaultAsync(cancellationToken);
}
