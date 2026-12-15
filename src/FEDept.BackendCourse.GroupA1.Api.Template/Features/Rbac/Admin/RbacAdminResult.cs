namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public enum RbacAdminErrorKind
{
    /// <summary>400 <c>validation_failed</c>.</summary>
    Validation,

    /// <summary>404 <c>not_found</c>.</summary>
    NotFound,

    /// <summary>409 with a specific code.</summary>
    Conflict,
}

/// <param name="Code">Machine-readable code of the problem response.</param>
/// <param name="Errors">Field errors for <see cref="RbacAdminErrorKind.Validation"/>.</param>
public sealed record RbacAdminError(
    RbacAdminErrorKind Kind, string Code, string Detail, IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public int Status => Kind switch
    {
        RbacAdminErrorKind.Validation => StatusCodes.Status400BadRequest,
        RbacAdminErrorKind.NotFound => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status409Conflict,
    };

    public static RbacAdminError Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new(RbacAdminErrorKind.Validation, "validation_failed", "The request is invalid.", errors);

    public static RbacAdminError NotFound(string what) =>
        new(RbacAdminErrorKind.NotFound, "not_found", $"The {what} was not found.");

    public static RbacAdminError Conflict(string code, string detail) =>
        new(RbacAdminErrorKind.Conflict, code, detail);

    public static readonly RbacAdminError LastManager = Conflict(
        "last_rbac_manager",
        "The change would leave no active user with rbac@manage.");
}

/// <summary>Either a value or an error.</summary>
public readonly record struct RbacAdminResult<T>(T? Value, RbacAdminError? Error)
{
    public static implicit operator RbacAdminResult<T>(T value) => new(value, null);

    public static implicit operator RbacAdminResult<T>(RbacAdminError error) => new(default, error);
}

/// <summary>The value of an operation without a response body (204).</summary>
public readonly record struct Unit;
