using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class UserDisplayNameTests
{
    [Fact]
    public void Null_ClearsTheName()
    {
        Assert.True(UserDisplayName.TryNormalize(null, out var name));
        Assert.Null(name);
    }

    [Theory]
    [InlineData("  Ann  ", "Ann")]
    [InlineData("Анна Иванова", "Анна Иванова")]
    [InlineData("é", "é")]
    [InlineData("😀", "😀")]
    public void Valid_IsTrimmedAndNfc(string input, string expected)
    {
        Assert.True(UserDisplayName.TryNormalize(input, out var name));
        Assert.Equal(expected, name);
    }

    [Fact]
    public void Length_IsCountedInCodePoints()
    {
        var emoji80 = string.Concat(Enumerable.Repeat("😀", 80));

        Assert.True(UserDisplayName.TryNormalize(emoji80, out _));
        Assert.True(UserDisplayName.TryNormalize(new string('a', 80), out _));
        Assert.False(UserDisplayName.TryNormalize(new string('a', 81), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0000b")]
    [InlineData("a\nb")]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0085b")]
    [InlineData("a\u009Fb")]
    public void Invalid_IsRejected(string input)
    {
        Assert.False(UserDisplayName.TryNormalize(input, out var name));
        Assert.Null(name);
    }

    [Fact]
    public void LoneSurrogate_IsRejected() =>
        Assert.False(UserDisplayName.TryNormalize("a" + (char)0xD800 + "b", out _));
}
