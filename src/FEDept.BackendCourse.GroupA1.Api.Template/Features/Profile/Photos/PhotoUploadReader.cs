using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

/// <param name="ContentType">The type the client declared for the part; checked against the content later.</param>
public sealed record UploadedPhoto(byte[] Content, string? ContentType);

/// <summary>
/// Reads <c>multipart/form-data</c> with exactly one part: a file named <c>file</c> of at most 5 MiB.
/// Reading stops as soon as the limit is passed; the original file name is never kept.
/// </summary>
public static class PhotoUploadReader
{
    public const string FieldName = "file";
    public const int MaxFileBytes = 5 * 1024 * 1024;

    public static async Task<ApiResult<UploadedPhoto>> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !string.Equals(mediaType.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return ApiProblem.UnsupportedMediaType("Send the photo as multipart/form-data.");
        }

        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrEmpty(boundary))
        {
            return Malformed("The multipart boundary is missing.");
        }

        var reader = new MultipartReader(boundary, request.Body) { HeadersLengthLimit = 16 * 1024 };
        UploadedPhoto? photo = null;
        try
        {
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (photo is not null
                    || !ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    || !disposition.IsFileDisposition()
                    || disposition.Name.Value?.Trim('"') != FieldName)
                {
                    return Malformed($"Send exactly one file in the '{FieldName}' field and nothing else.");
                }

                if (await ReadLimitedAsync(section.Body, cancellationToken) is not { } content)
                {
                    return ApiProblem.TooLarge("The file must not exceed 5 MiB.");
                }

                photo = new UploadedPhoto(content, section.ContentType);
            }
        }
        catch (InvalidDataException)
        {
            return Malformed("The multipart body is malformed.");
        }

        return photo is null ? Malformed($"The '{FieldName}' file is required.") : photo;
    }

    /// <returns><c>null</c> as soon as the content is larger than the limit.</returns>
    private static async Task<byte[]?> ReadLimitedAsync(Stream body, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxFileBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static ApiProblem Malformed(string detail) => ApiProblem.BadRequest("invalid_multipart", detail);
}
