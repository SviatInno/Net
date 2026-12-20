namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed record AdminOperation(Guid ActorUserId, string Name, string EntityType, string? EntityId)
{
    public static AdminOperation For(Guid actor, string name, string entityType, string? rawId = null) =>
        new(actor, name, entityType, rawId is null ? null : rawId.Length <= 36 ? rawId : rawId[..36]);
}

public static class RbacAdminEntities
{
    public const string Role = "role";
    public const string Permission = "permission";
    public const string Grant = "grant";
    public const string UserRoles = "user_roles";
    public const string User = "user";
}
