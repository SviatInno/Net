using System.Security.Claims;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary>
/// Both operations require an active session (401) and <c>users@read</c> (403) before the handler runs;
/// the handler checks <c>users@read_any</c> for a foreign id before any lookup.
/// </summary>
public static class ProfileEndpoints
{
    public const string PhotoContentType = "image/webp";

    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/users/{userId}")
            .WithTags("Users")
            .RequirePermission(RbacCatalog.Permissions.Users, RbacCatalog.UserActions.Read)
            .RequireRateLimiting(ProfileRateLimiting.PolicyName)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("", GetProfileAsync)
            .WithName("GetUserProfile")
            .WithSummary("Safe profile of a user")
            .WithDescription("Own profile needs users@read; another user's profile also needs users@read_any.");

        group.MapGet("/photo", GetPhotoAsync)
            .WithName("GetUserPhoto")
            .WithSummary("Profile photo of a user (WebP)")
            .WithDescription("Same access rules as the profile. 404 when no photo is set or the user is being or has been deleted.")
            .Produces(StatusCodes.Status200OK, typeof(Stream), PhotoContentType);

        return app;
    }

    private static async Task<Results<Ok<UserProfileResponse>, ProblemHttpResult>> GetProfileAsync(
        string userId, ClaimsPrincipal user, HttpContext http, UserProfileService service, CancellationToken cancellationToken)
    {
        var result = await service.GetProfileAsync(new ProfileRequest(user.GetUserId(), userId, http.TraceIdentifier), cancellationToken);
        return result.Outcome == ProfileOutcome.Ok ? TypedResults.Ok(result.Value!) : Problem(result.Outcome);
    }

    private static async Task<IResult> GetPhotoAsync(
        string userId, ClaimsPrincipal user, HttpContext http, UserProfileService service, CancellationToken cancellationToken)
    {
        var result = await service.GetPhotoAsync(new ProfileRequest(user.GetUserId(), userId, http.TraceIdentifier), cancellationToken);
        if (result.Outcome != ProfileOutcome.Ok)
        {
            return Problem(result.Outcome);
        }

        var photo = result.Value!;
        http.Response.RegisterForDisposeAsync(photo);
        http.Response.ContentLength = photo.Length;
        http.Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        http.Response.Headers.CacheControl = "private, max-age=300";
        return TypedResults.Stream(photo.Content!, PhotoContentType);
    }

    private static ProblemHttpResult Problem(ProfileOutcome outcome)
    {
        var (status, code, title, detail) = outcome switch
        {
            ProfileOutcome.InvalidId => (StatusCodes.Status400BadRequest, "validation_failed", "Validation failed",
                "userId must be 1 to 128 characters: letters, digits, '_' or '-'."),
            ProfileOutcome.Forbidden => (StatusCodes.Status403Forbidden, "forbidden", "Forbidden", "You do not have access to this operation."),
            ProfileOutcome.NotFound => (StatusCodes.Status404NotFound, "not_found", "Not found", "The requested resource was not found."),
            _ => (StatusCodes.Status503ServiceUnavailable, "service_unavailable", "Service unavailable",
                "A required service is temporarily unavailable. Try again later."),
        };
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        problem.Extensions["code"] = code;
        return TypedResults.Problem(problem);
    }
}
