namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// Names of the permissions, actions and roles created by the bootstrap. Protected endpoints
/// reference permissions and actions through these constants; the client never chooses them.
/// </summary>
public static class RbacCatalog
{
    public static class Permissions
    {
        public const string Rbac = "rbac";
        public const string Users = "users";
    }

    public static class RbacActions
    {
        public const string Manage = "manage";
    }

    public static class UserActions
    {
        public const string Read = "read";
        public const string ReadAny = "read_any";
        public const string Update = "update";
        public const string UpdateAny = "update_any";
        public const string Delete = "delete";
        public const string DeleteAny = "delete_any";
        public const string List = "list";

        public static readonly IReadOnlyList<string> All = [Read, ReadAny, Update, UpdateAny, Delete, DeleteAny, List];

        /// <summary>What the default <see cref="Roles.User"/> role is granted: own profile only.</summary>
        public static readonly IReadOnlyList<string> Own = [Read, Update, Delete];
    }

    public static class Roles
    {
        /// <summary>Default role of every active user.</summary>
        public const string User = "user";

        /// <summary>RBAC administrator with every <c>users</c> action.</summary>
        public const string Admin = "admin";
    }
}
