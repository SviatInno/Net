using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;

/// <summary>An API error: HTTP status, machine-readable <c>code</c> and optional details.</summary>
public sealed record ApiProblem(
    int Status,
    string Code,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    TimeSpan? RetryAfter = null,
    IReadOnlyDictionary<string, object?>? Extensions = null)
{
    public static ApiProblem Validation(string field, string message) =>
        Validation(new Dictionary<string, string[]> { [field] = [message] });

    public static ApiProblem Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "The request is invalid.", errors);

    public static ApiProblem BadRequest(string code, string detail) =>
        new(StatusCodes.Status400BadRequest, code, "Bad request", detail);

    public static ApiProblem InvalidSession() =>
        new(StatusCodes.Status401Unauthorized, "invalid_session", "Unauthorized", "The session is invalid or has expired. Sign in again.");

    public static ApiProblem Forbidden() =>
        new(StatusCodes.Status403Forbidden, "forbidden", "Forbidden", "You do not have access to this operation.");

    public static ApiProblem NotFound() =>
        new(StatusCodes.Status404NotFound, "not_found", "Not found", "The requested resource was not found.");

    public static ApiProblem Conflict(string code, string detail) =>
        new(StatusCodes.Status409Conflict, code, "Conflict", detail);

    public static ApiProblem TooLarge(string detail) =>
        new(StatusCodes.Status413PayloadTooLarge, "content_too_large", "Content too large", detail);

    public static ApiProblem UnsupportedMediaType(string detail) =>
        new(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type", "Unsupported media type", detail);

    public static ApiProblem TooManyRequests(string code, string detail, TimeSpan? retryAfter = null) =>
        new(StatusCodes.Status429TooManyRequests, code, "Too many requests", detail, RetryAfter: retryAfter,
            Extensions: retryAfter is { } delay
                ? new Dictionary<string, object?> { ["retryAfterSeconds"] = ProblemResponses.RetryAfterSeconds(delay) }
                : null);

    public static ApiProblem Unavailable(string detail = "A required service is temporarily unavailable. Try again later.") =>
        new(StatusCodes.Status503ServiceUnavailable, "service_unavailable", "Service unavailable", detail);

    public ProblemHttpResult ToResult(HttpResponse response)
    {
        if (RetryAfter is { } retryAfter)
        {
            response.Headers.RetryAfter = ProblemResponses.RetryAfterSeconds(retryAfter).ToString(CultureInfo.InvariantCulture);
        }

        var problem = Errors is null ? new ProblemDetails() : new HttpValidationProblemDetails(Errors.ToDictionary());
        problem.Status = Status;
        problem.Title = Title;
        problem.Detail = Detail;
        problem.Extensions["code"] = Code;
        foreach (var (key, value) in Extensions ?? new Dictionary<string, object?>())
        {
            problem.Extensions[key] = value;
        }

        return TypedResults.Problem(problem);
    }
}

/// <summary>A value or an <see cref="ApiProblem"/>, never both.</summary>
public readonly record struct ApiResult<T>(T? Value, ApiProblem? Problem)
{
    public static implicit operator ApiResult<T>(T value) => new(value, null);

    public static implicit operator ApiResult<T>(ApiProblem problem) => new(default, problem);
}
