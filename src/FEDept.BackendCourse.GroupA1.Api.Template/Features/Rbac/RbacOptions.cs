using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// RBAC settings from flat configuration keys (environment variables of the same name).
/// <c>RBAC_BOOTSTRAP_ADMIN_USER_ID</c> is optional: without it the bootstrap waits and RBAC stays
/// empty (everything denied). A value that is not a user id stops the application at startup.
/// </summary>
public sealed class RbacOptions
{
    public const string BootstrapAdminUserIdKey = "RBAC_BOOTSTRAP_ADMIN_USER_ID";

    /// <summary>The existing user who receives the <c>admin</c> role from the bootstrap.</summary>
    public Guid? BootstrapAdminUserId { get; set; }

    /// <summary>Set when the configured value is present but not a user id.</summary>
    public bool BootstrapAdminUserIdInvalid { get; set; }

    internal static void Bind(RbacOptions options, IConfiguration configuration)
    {
        var value = configuration[BootstrapAdminUserIdKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (Guid.TryParse(value.Trim(), out var userId) && userId != Guid.Empty)
        {
            options.BootstrapAdminUserId = userId;
        }
        else
        {
            options.BootstrapAdminUserIdInvalid = true;
        }
    }
}

internal sealed class RbacOptionsValidator : IValidateOptions<RbacOptions>
{
    public ValidateOptionsResult Validate(string? name, RbacOptions options) =>
        options.BootstrapAdminUserIdInvalid
            ? ValidateOptionsResult.Fail($"{RbacOptions.BootstrapAdminUserIdKey} must be the id of an existing user.")
            : ValidateOptionsResult.Success;
}
