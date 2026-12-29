using System.Security.Claims;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary>
/// Profile changes. Every operation needs an active session (401), the CSRF check for cross-origin
/// requests (403) and <c>users@update</c> (403) before the handler; foreign targets and the email and
/// status fields also need <c>users@update_any</c>, checked before the target is looked up.
/// </summary>
public static class ProfileEditEndpoints
{
    public const string WriteRateLimitPolicy = "profile-write";

    public static IEndpointRouteBuilder MapProfileEditEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/users/{userId}")
            .WithTags("Users")
            .RequirePermission(RbacCatalog.Permissions.Users, RbacCatalog.UserActions.Update)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPatch("", PatchAsync)
            .RequireRateLimiting(WriteRateLimitPolicy)
            .WithName("UpdateUserProfile")
            .WithSummary("Change displayName; email and status need users@update_any")
            .Accepts<ProfilePatchDocument>("application/json")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        group.MapPut("/photo", UploadPhotoAsync)
            .RequireRateLimiting(WriteRateLimitPolicy)
            .WithName("UploadUserPhoto")
            .WithSummary("Replace the profile photo: one JPEG, PNG or WebP file of at most 5 MiB in the 'file' field")
            .Accepts<IFormFile>("multipart/form-data")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        group.MapDelete("/photo", ClearPhotoAsync)
            .RequireRateLimiting(WriteRateLimitPolicy)
            .WithName("ClearUserPhoto")
            .WithSummary("Remove the profile photo; the object is deleted in the background")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/email-change", StartEmailChangeAsync)
            .WithName("StartEmailChange")
            .WithSummary("Send a code or link to the new email (own account only)")
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/email-change/resend", ResendEmailChangeAsync)
            .WithName("ResendEmailChange")
            .WithSummary("Send a new code or link for the challenge; at most once per 60 seconds")
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/email-change/confirm", ConfirmEmailChangeAsync)
            .WithName("ConfirmEmailChange")
            .WithSummary("Confirm with challengeId + code (OTP) or token (magic link) and the same session")
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Results<Ok<UserProfileResponse>, ProblemHttpResult>> PatchAsync(
        string userId, ClaimsPrincipal user, HttpRequest request, ProfileEditService service, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType())
        {
            return ApiProblem.UnsupportedMediaType("Send the changes as application/json.").ToResult(request.HttpContext.Response);
        }

        var body = await ReadBodyAsync(request, ProfilePatch.MaxBodyBytes, cancellationToken);
        var patch = body is null ? ApiProblem.Validation("body", "The body is too large.") : ProfilePatch.Parse(body);
        return patch.Problem is { } invalid
            ? invalid.ToResult(request.HttpContext.Response)
            : ToOk(await service.PatchAsync(user.GetUserId(), userId, patch.Value!, cancellationToken), request.HttpContext.Response);
    }

    private static async Task<Results<Ok<UserProfileResponse>, ProblemHttpResult>> UploadPhotoAsync(
        string userId, ClaimsPrincipal user, HttpRequest request, PhotoEditService service, CancellationToken cancellationToken) =>
        ToOk(
            await service.UploadAsync(user.GetUserId(), userId, ct => PhotoUploadReader.ReadAsync(request, ct), cancellationToken),
            request.HttpContext.Response);

    private static async Task<Results<NoContent, ProblemHttpResult>> ClearPhotoAsync(
        string userId, ClaimsPrincipal user, HttpResponse response, PhotoEditService service, CancellationToken cancellationToken)
    {
        var result = await service.ClearAsync(user.GetUserId(), userId, cancellationToken);
        return result.Problem is { } problem ? problem.ToResult(response) : TypedResults.NoContent();
    }

    private static async Task<Results<Accepted<EmailChangePendingResponse>, ProblemHttpResult>> StartEmailChangeAsync(
        string userId, [FromBody] EmailChangeRequest body, ClaimsPrincipal user, HttpResponse response,
        EmailChangeService service, CancellationToken cancellationToken) =>
        ToAccepted(await service.StartAsync(user.GetUserId(), userId, body, cancellationToken), response);

    private static async Task<Results<Accepted<EmailChangePendingResponse>, ProblemHttpResult>> ResendEmailChangeAsync(
        string userId, [FromBody] EmailChangeResendRequest body, ClaimsPrincipal user, HttpResponse response,
        EmailChangeService service, CancellationToken cancellationToken) =>
        ToAccepted(await service.ResendAsync(user.GetUserId(), userId, body, cancellationToken), response);

    private static async Task<Results<Ok<UserProfileResponse>, ProblemHttpResult>> ConfirmEmailChangeAsync(
        string userId, [FromBody] EmailChangeConfirmRequest body, ClaimsPrincipal user, HttpResponse response,
        EmailChangeService service, CancellationToken cancellationToken) =>
        ToOk(await service.ConfirmAsync(user.GetUserId(), userId, body, cancellationToken), response);

    private static Results<Ok<T>, ProblemHttpResult> ToOk<T>(ApiResult<T> result, HttpResponse response) =>
        result.Problem is { } problem ? problem.ToResult(response) : TypedResults.Ok(result.Value!);

    private static Results<Accepted<T>, ProblemHttpResult> ToAccepted<T>(ApiResult<T> result, HttpResponse response) =>
        result.Problem is { } problem ? problem.ToResult(response) : TypedResults.Accepted((string?)null, result.Value!);

    /// <returns><c>null</c> when the body is longer than <paramref name="limit"/>.</returns>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>OpenAPI shape of the PATCH body: one to three of these fields.</summary>
    public sealed record ProfilePatchDocument(string? DisplayName, string? Email, string? Status);
}
