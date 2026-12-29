using System.Security.Cryptography;
using System.Text;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Registration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

/// <summary>
/// HMAC-SHA256 of email change secrets with <c>EMAIL_CHANGE_HMAC_KEY</c>, a key of its own: it must
/// be at least 32 bytes and differ from the JWT, registration, login challenge and audit keys.
/// Secret generation and the token format are shared with login (<see cref="LoginSecrets"/>).
/// </summary>
public sealed class EmailChangeSecrets
{
    private readonly byte[] _key;

    public EmailChangeSecrets(
        IOptions<EmailChangeOptions> options, IOptions<AuthKeysOptions> authKeys, IOptions<RegistrationOptions> registration)
    {
        _key = options.Value.HmacKey;
        KeyProblem = FindKeyProblem(_key, authKeys.Value, registration.Value);
    }

    /// <summary><c>null</c> when the key is usable; otherwise why not (names the setting, never the value).</summary>
    public string? KeyProblem { get; }

    public byte[] Hash(LoginChallengeMethod method, string secret)
    {
        if (KeyProblem is not null)
        {
            throw new InvalidOperationException(KeyProblem);
        }

        return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"email_change:{LoginChallengeMethods.ToName(method)}:{secret}"));
    }

    public bool Matches(byte[] storedHash, LoginChallengeMethod method, string secret) =>
        CryptographicOperations.FixedTimeEquals(storedHash, Hash(method, secret));

    private static string? FindKeyProblem(byte[] key, AuthKeysOptions authKeys, RegistrationOptions registration)
    {
        if (key.Length < AuthKeysOptions.MinKeyBytes)
        {
            return $"{EmailChangeOptions.HmacKeyKey} is required: base64 of at least {AuthKeysOptions.MinKeyBytes} random bytes.";
        }

        byte[][] others =
        [
            authKeys.JwtAccessSecret, authKeys.JwtRefreshSecret, authKeys.LoginChallengeHmacKey, authKeys.AuditHmacKey,
            registration.HasValidHmacKey() ? registration.GetHmacKeyBytes() : [],
        ];
        return others.Any(other => other.AsSpan().SequenceEqual(key))
            ? $"{EmailChangeOptions.HmacKeyKey} must differ from every other application key."
            : null;
    }
}

/// <summary>Readiness: not ready without a usable email change key.</summary>
internal sealed class EmailChangeKeyHealthCheck(EmailChangeSecrets secrets) : IHealthCheck
{
    public const string Name = "email_change_key";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(secrets.KeyProblem is { } problem ? HealthCheckResult.Unhealthy(problem) : HealthCheckResult.Healthy());
}
