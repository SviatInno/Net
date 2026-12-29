using System.Threading.RateLimiting;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

/// <summary>At most five email change emails per user per hour (sliding window, per instance).</summary>
public sealed class EmailChangeSendLimiter : IDisposable
{
    public const int EmailsPerHour = 5;

    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(userId =>
        RateLimitPartition.GetSlidingWindowLimiter(userId, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = EmailsPerHour,
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 12,
            QueueLimit = 0,
        }));

    public bool TryAcquire(Guid userId)
    {
        using var lease = _limiter.AttemptAcquire(userId);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
