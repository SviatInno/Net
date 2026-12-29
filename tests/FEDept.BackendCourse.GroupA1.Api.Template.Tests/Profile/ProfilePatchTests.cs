using System.Text;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class ProfilePatchTests
{
    private static ProfilePatch Valid(string json)
    {
        var result = ProfilePatch.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Null(result.Problem);
        return result.Value!;
    }

    private static IReadOnlyDictionary<string, string[]> Errors(string json) =>
        ProfilePatch.Parse(Encoding.UTF8.GetBytes(json)).Problem!.Errors!;

    [Fact]
    public void AllFields_AreNormalized()
    {
        var patch = Valid("""{"displayName":"  Ann ","email":"  Ann+Tag@Example.COM ","status":"blocked"}""");

        Assert.True(patch.HasDisplayName);
        Assert.Equal("Ann", patch.DisplayName);
        Assert.Equal("ann+tag@example.com", patch.Email);
        Assert.Equal(UserStatus.Blocked, patch.Status);
        Assert.True(patch.NeedsUpdateAny);
        Assert.Equal(["displayName", "email", "status"], patch.FieldNames);
    }

    [Fact]
    public void NullDisplayName_ClearsIt_AndNeedsNoAdminRight()
    {
        var patch = Valid("""{"displayName":null}""");

        Assert.True(patch.HasDisplayName);
        Assert.Null(patch.DisplayName);
        Assert.False(patch.NeedsUpdateAny);
    }

    [Theory]
    [InlineData("""{}""", "body")]
    [InlineData("""{"displayName":"a","displayName":"b"}""", "displayName")]
    [InlineData("""{"id":"x"}""", "id")]
    [InlineData("""{"photoUrl":null}""", "photoUrl")]
    [InlineData("""{"password":"secret"}""", "password")]
    [InlineData("""{"roles":["admin"]}""", "roles")]
    [InlineData("""{"DisplayName":"Ann"}""", "DisplayName")]
    [InlineData("""{"displayName":"   "}""", "displayName")]
    [InlineData("""{"displayName":42}""", "displayName")]
    [InlineData("""{"displayName":{"a":1}}""", "displayName")]
    [InlineData("""{"email":null}""", "email")]
    [InlineData("""{"email":"not-an-email"}""", "email")]
    [InlineData("""{"status":null}""", "status")]
    [InlineData("""{"status":"deleted"}""", "status")]
    [InlineData("""{"status":"pending"}""", "status")]
    public void InvalidBodies_NameTheField(string json, string field) => Assert.Contains(field, Errors(json).Keys);

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("""{"displayName":"a",}""")]
    [InlineData("""{"displayName":"a"} {}""")]
    [InlineData("""{"displayName":"a" """)]
    public void NotAJsonObject_IsRejected(string json) => Assert.Contains("body", Errors(json).Keys);
}
