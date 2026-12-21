using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

[Collection(PostgresCollection.Name)]
public sealed class UserProfileSchemaTests(PostgresFixture postgres)
{
    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(postgres.ConnectionString).Options);

    private static User NewUser(string? displayName = null, string? photoKey = null) => new()
    {
        Id = Guid.NewGuid(),
        Email = TestData.NewEmail(),
        PasswordHash = "not-a-real-hash",
        Status = UserStatus.Active,
        DisplayName = displayName,
        PhotoKey = photoKey,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task ProfileFields_AreOptional_AndRoundTrip()
    {
        var empty = NewUser();
        var full = NewUser("Анна 😀", "photos/0f3c");
        await using (var db = NewDb())
        {
            db.Users.AddRange(empty, full);
            await db.SaveChangesAsync();
        }

        await using var read = NewDb();
        var stored = await read.Users.AsNoTracking().Where(u => u.Id == empty.Id || u.Id == full.Id).ToDictionaryAsync(u => u.Id);
        Assert.Null(stored[empty.Id].DisplayName);
        Assert.Null(stored[empty.Id].PhotoKey);
        Assert.Equal("Анна 😀", stored[full.Id].DisplayName);
        Assert.Equal("photos/0f3c", stored[full.Id].PhotoKey);
    }

    [Fact]
    public async Task EightyCodePoints_FitTheColumn()
    {
        await using var db = NewDb();
        db.Users.Add(NewUser(string.Concat(Enumerable.Repeat("😀", 80))));
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(null, "")]
    public async Task EmptyValues_AreRejectedByTheDatabase(string? displayName, string? photoKey)
    {
        await using var db = NewDb();
        db.Users.Add(NewUser(displayName, photoKey));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }
}
