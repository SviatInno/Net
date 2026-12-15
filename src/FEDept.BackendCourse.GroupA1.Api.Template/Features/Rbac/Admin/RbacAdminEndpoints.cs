using System.Security.Claims;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

/// <summary>
/// RBAC administration API. The whole group requires <c>rbac@manage</c>: without it the answer is 403
/// before any lookup, so 404 is only seen by administrators.
/// </summary>
public static class RbacAdminEndpoints
{
    public static IEndpointRouteBuilder MapRbacAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin/rbac")
            .WithTags("RBAC")
            .RequirePermission(RbacCatalog.Permissions.Rbac, RbacCatalog.RbacActions.Manage)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // Roles
        group.MapGet("/roles", async (RbacAdminService service, CancellationToken ct) => TypedResults.Ok(await service.ListRolesAsync(ct)))
            .WithName("ListRoles")
            .WithSummary("List roles");
        group.MapPost("/roles", async ([FromBody] RoleRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Created(await service.CreateRoleAsync(user.GetUserId(), request, ct)))
            .WithName("CreateRole")
            .WithSummary("Create a role")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPut("/roles/{roleId}", async (string roleId, [FromBody] RoleRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Ok(await service.ReplaceRoleAsync(user.GetUserId(), roleId, request, ct)))
            .WithName("ReplaceRole")
            .WithSummary("Replace the name and description of a role")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapDelete("/roles/{roleId}", async (string roleId, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Deleted(await service.DeleteRoleAsync(user.GetUserId(), roleId, ct)))
            .WithName("DeleteRole")
            .WithSummary("Delete a role without grants and without users")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Permissions
        group.MapGet("/permissions", async (RbacAdminService service, CancellationToken ct) => TypedResults.Ok(await service.ListPermissionsAsync(ct)))
            .WithName("ListPermissions")
            .WithSummary("List permissions with their actions");
        group.MapPost("/permissions", async ([FromBody] PermissionRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Created(await service.CreatePermissionAsync(user.GetUserId(), request, ct)))
            .WithName("CreatePermission")
            .WithSummary("Create a permission with 1 to 64 actions")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPut("/permissions/{permissionId}", async (string permissionId, [FromBody] PermissionRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Ok(await service.ReplacePermissionAsync(user.GetUserId(), permissionId, request, ct)))
            .WithName("ReplacePermission")
            .WithSummary("Replace a permission and its whole set of actions")
            .WithDescription("Removing an action granted explicitly to a role is 409; all-actions grants cover the remaining and any new actions.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapDelete("/permissions/{permissionId}", async (string permissionId, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Deleted(await service.DeletePermissionAsync(user.GetUserId(), permissionId, ct)))
            .WithName("DeletePermission")
            .WithSummary("Delete a permission that is not granted to any role")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Grants
        group.MapGet("/grants", async (RbacAdminService service, CancellationToken ct) => TypedResults.Ok(await service.ListGrantsAsync(ct)))
            .WithName("ListGrants")
            .WithSummary("List grants of permissions to roles");
        group.MapPost("/grants", async ([FromBody] GrantRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Created(await service.CreateGrantAsync(user.GetUserId(), request, ct)))
            .WithName("CreateGrant")
            .WithSummary("Grant a permission to a role")
            .WithDescription("Missing or empty actions grant every current and future action of the permission.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPut("/grants/{grantId}", async (string grantId, [FromBody] GrantRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Ok(await service.ReplaceGrantAsync(user.GetUserId(), grantId, request, ct)))
            .WithName("ReplaceGrant")
            .WithSummary("Replace a grant")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapDelete("/grants/{grantId}", async (string grantId, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Deleted(await service.DeleteGrantAsync(user.GetUserId(), grantId, ct)))
            .WithName("DeleteGrant")
            .WithSummary("Delete a grant")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // User roles
        group.MapGet("/users/{userId}/roles", async (string userId, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Ok(await service.GetUserRolesAsync(user.GetUserId(), userId, ct)))
            .WithName("GetUserRoles")
            .WithSummary("Role ids of a user")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/users/{userId}/roles", async (string userId, [FromBody] UserRolesRequest request, ClaimsPrincipal user, RbacAdminService service, CancellationToken ct) =>
                Ok(await service.ReplaceUserRolesAsync(user.GetUserId(), userId, request, ct)))
            .WithName("ReplaceUserRoles")
            .WithSummary("Replace the whole list of roles of a user")
            .WithDescription("An empty list removes every role. A change that leaves no active user with rbac@manage is 409.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static Results<Created<T>, ProblemHttpResult> Created<T>(RbacAdminResult<T> result) =>
        result.Error is { } error ? Problem(error) : TypedResults.Created((string?)null, result.Value!);

    private static Results<Ok<T>, ProblemHttpResult> Ok<T>(RbacAdminResult<T> result) =>
        result.Error is { } error ? Problem(error) : TypedResults.Ok(result.Value!);

    private static Results<NoContent, ProblemHttpResult> Deleted(RbacAdminResult<Unit> result) =>
        result.Error is { } error ? Problem(error) : TypedResults.NoContent();

    private static ProblemHttpResult Problem(RbacAdminError error)
    {
        var problem = error.Errors is null
            ? new ProblemDetails()
            : new HttpValidationProblemDetails(error.Errors.ToDictionary());
        problem.Status = error.Status;
        problem.Title = error.Kind switch
        {
            RbacAdminErrorKind.Validation => "Validation failed",
            RbacAdminErrorKind.NotFound => "Not found",
            _ => "Conflict",
        };
        problem.Detail = error.Detail;
        problem.Extensions["code"] = error.Code;
        return TypedResults.Problem(problem);
    }
}
