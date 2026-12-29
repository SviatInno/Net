using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

/// <summary>Photos in an S3-compatible bucket (AWS S3, MinIO and others). Production storage.</summary>
public sealed partial class S3PhotoStorage(IAmazonS3 s3, string bucket, ILogger<S3PhotoStorage> logger) : IPhotoStorage
{
    public async Task<PhotoReadResult> ReadAsync(string key, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        try
        {
            var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }, cancellationToken);
            return PhotoReadResult.Found(response.ResponseStream, response.ContentLength, response);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return PhotoReadResult.NotFound;
        }
        catch (Exception exception) when (IsUnavailable(exception, cancellationToken))
        {
            LogUnavailable(logger, "read", exception.GetType().Name);
            return PhotoReadResult.Unavailable;
        }
    }

    /// <remarks>S3 deletes are idempotent, so existence is checked first to report not_found.</remarks>
    public async Task<PhotoStorageStatus> DeleteAsync(string key, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        try
        {
            await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, cancellationToken);
            await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key }, cancellationToken);
            return PhotoStorageStatus.Found;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return PhotoStorageStatus.NotFound;
        }
        catch (Exception exception) when (IsUnavailable(exception, cancellationToken))
        {
            LogUnavailable(logger, "delete", exception.GetType().Name);
            return PhotoStorageStatus.Unavailable;
        }
    }

    public async Task<bool> WriteAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        try
        {
            using var stream = new MemoryStream(content.ToArray(), writable: false);
            await s3.PutObjectAsync(
                new PutObjectRequest { BucketName = bucket, Key = key, InputStream = stream, ContentType = "image/webp" },
                cancellationToken);
            return true;
        }
        catch (Exception exception) when (IsUnavailable(exception, cancellationToken))
        {
            LogUnavailable(logger, "write", exception.GetType().Name);
            return false;
        }
    }

    // A timeout is a cancellation the caller did not ask for.
    private static bool IsUnavailable(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        AmazonServiceException or AmazonClientException or HttpRequestException or IOException => true,
        _ => false,
    };

    [LoggerMessage(EventId = 4000, Level = LogLevel.Warning, Message = "Photo storage unavailable on {Operation}: {ErrorType}")]
    private static partial void LogUnavailable(ILogger logger, string operation, string errorType);
}
