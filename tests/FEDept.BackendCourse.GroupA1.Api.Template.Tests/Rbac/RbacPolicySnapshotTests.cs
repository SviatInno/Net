using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using Xunit;
using static FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.RbacPolicySnapshot;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>Evaluation and validation of a policy snapshot, without a database (task A3).</summary>
public sealed class RbacPolicySnapshotTests
{
    private static readonly Guid Reader = Guid.NewGuid();
    private static readonly Guid Writer = Guid.NewGuid();
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Docs = Guid.NewGuid();
    private static readonly Guid Users = Guid.NewGuid();

    private static RbacPolicySnapshot Policy() => Create(
        7,
        [Reader, Writer, Owner],
        [new PermissionData(Docs, "docs", ["read", "write", "delete"]), new PermissionData(Users, "users", ["read"])],
        [
            new GrantData(Reader, Docs, false, ["read"]),
            new GrantData(Writer, Docs, false, ["write"]),
            new GrantData(Owner, Docs, true, []),
        ]);

    [Fact]
    public void ExplicitGrant_CoversOnlyListedActions()
    {
        var policy = Policy();

        Assert.True(policy.Allows([Reader], "docs", "read"));
        Assert.False(policy.Allows([Reader], "docs", "write"));
        Assert.False(policy.Allows([Reader], "users", "read"));
    }

    [Fact]
    public void Roles_AreCombined()
    {
        var policy = Policy();

        Assert.True(policy.Allows([Reader, Writer], "docs", "read"));
        Assert.True(policy.Allows([Reader, Writer], "docs", "write"));
        Assert.False(policy.Allows([Reader, Writer], "docs", "delete"));
    }

    [Fact]
    public void AllActionsGrant_CoversEveryCurrentAction_ButNotUnknownOnes()
    {
        var policy = Policy();

        Assert.True(policy.Allows([Owner], "docs", "read"));
        Assert.True(policy.Allows([Owner], "docs", "delete"));
        Assert.False(policy.Allows([Owner], "docs", "publish"));
        Assert.False(policy.Allows([Owner], "users", "read"));
    }

    [Theory]
    [InlineData("DOCS", "read")]
    [InlineData("docs", "READ")]
    [InlineData(" docs", "read")]
    [InlineData("unknown", "read")]
    [InlineData("", "")]
    public void UnknownOrNotNormalizedNames_AreDenied(string permission, string action) =>
        Assert.False(Policy().Allows([Reader, Writer, Owner], permission, action));

    [Fact]
    public void NoRolesOrUnknownRoles_AreDenied()
    {
        var policy = Policy();

        Assert.False(policy.Allows([], "docs", "read"));
        Assert.False(policy.Allows([Guid.NewGuid()], "docs", "read"));
    }

    [Fact]
    public void EmptyPolicy_DeniesEverything() =>
        Assert.False(Create(0, [], [], []).Allows([Reader], "docs", "read"));

    public static TheoryData<string, GrantData> InvalidGrants => new()
    {
        { "grant_unknown_role", new GrantData(Guid.NewGuid(), Docs, true, []) },
        { "grant_unknown_permission", new GrantData(Reader, Guid.NewGuid(), true, []) },
        { "grant_actions_mismatch", new GrantData(Reader, Docs, true, ["read"]) },
        { "grant_actions_mismatch", new GrantData(Reader, Docs, false, []) },
        { "grant_unknown_action", new GrantData(Reader, Docs, false, ["publish"]) },
    };

    [Theory]
    [MemberData(nameof(InvalidGrants))]
    public void InconsistentGrant_IsRejected(string reason, GrantData grant)
    {
        var exception = Assert.Throws<RbacPolicyInvalidException>(() => Create(
            1, [Reader], [new PermissionData(Docs, "docs", ["read"])], [grant]));

        Assert.Equal(reason, exception.Message);
    }

    [Fact]
    public void DuplicateGrantOrPermission_IsRejected()
    {
        Assert.Equal("duplicate_grant", Assert.Throws<RbacPolicyInvalidException>(() => Create(
            1,
            [Reader],
            [new PermissionData(Docs, "docs", ["read"])],
            [new GrantData(Reader, Docs, true, []), new GrantData(Reader, Docs, false, ["read"])])).Message);

        Assert.Equal("duplicate_permission_name", Assert.Throws<RbacPolicyInvalidException>(() => Create(
            1,
            [],
            [new PermissionData(Docs, "docs", ["read"]), new PermissionData(Users, "docs", ["read"])],
            [])).Message);
    }
}
