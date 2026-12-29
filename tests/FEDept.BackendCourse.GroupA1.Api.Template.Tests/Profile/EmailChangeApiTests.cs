using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>Self-service email change of <c>UserId</c> (users@update) with OTP, the default method.</summary>
[Collection(PostgresCollection.Name)]
public sealed class EmailChangeApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    private string Path(string suffix = "") => $"/users/{UserId}/email-change{suffix}";

    private async Task<(Guid ChallengeId, string NewEmail)> StartAsync(string? newEmail = null)
    {
        newEmail ??= TestData.NewEmail("new");
        using var response = await PostAsync(Path(), new { newEmail }, UserId);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return ((await ReadAsync<PendingBody>(response)).ChallengeId, newEmail);
    }

    private Task<HttpResponseMessage> ConfirmAsync(Guid challengeId, string code) =>
        PostAsync(Path("/confirm"), new { challengeId, code }, UserId);

    private async Task<string> EmailOfAsync(Guid userId)
    {
        await using var db = NewDb();
        return (await db.Users.SingleAsync(u => u.Id == userId)).Email;
    }

    private async Task<EmailChangeChallenge> ChallengeAsync(Guid id)
    {
        await using var db = NewDb();
        return await db.EmailChangeChallenges.SingleAsync(c => c.Id == id);
    }

    [Fact]
    public async Task Start_SendsACodeToTheNewAddressOnly_AndConfirmChangesTheEmail()
    {
        var oldEmail = await EmailOfAsync(UserId);
        using var started = await PostAsync(Path(), new { newEmail = " New+Tag@Example.com " }, UserId);

        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var raw = await started.Content.ReadAsStringAsync();
        var pending = JsonSerializer.Deserialize<PendingBody>(raw, Json)!;
        Assert.Equal((true, "otp", 600, 60), (pending.ConfirmationRequired, pending.Method, pending.ExpiresInSeconds, pending.ResendAfterSeconds));
        Assert.DoesNotContain("example.com", raw, StringComparison.OrdinalIgnoreCase);
        var email = Assert.Single(Api.Emails.Sent);
        Assert.Equal("new+tag@example.com", email.To);

        using var confirmed = await ConfirmAsync(pending.ChallengeId, Api.Emails.LastCodeFor("new+tag@example.com"));

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal("new+tag@example.com", await EmailOfAsync(UserId));
        Assert.Equal(EmailChangeConsumedReason.Confirmed, (await ChallengeAsync(pending.ChallengeId)).ConsumedReason);
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains("new+tag") || e.Contains(oldEmail));

        using var again = await ConfirmAsync(pending.ChallengeId, Api.Emails.LastCodeFor("new+tag@example.com"));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task OnlyTheUserThemself_CanStartIt()
    {
        using var response = await PostAsync($"/users/{AdminId}/email-change", new { newEmail = TestData.NewEmail() }, UserId);
        using var asAdmin = await PostAsync(Path(), new { newEmail = TestData.NewEmail() }, AdminId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asAdmin.StatusCode);
        Assert.Empty(Api.Emails.Sent);
    }

    [Fact]
    public async Task CurrentOrTakenAddress_Is409_AndInvalidIs400()
    {
        using var current = await PostAsync(Path(), new { newEmail = (await EmailOfAsync(UserId)).ToUpperInvariant() }, UserId);
        using var taken = await PostAsync(Path(), new { newEmail = await EmailOfAsync(AdminId) }, UserId);
        using var invalid = await PostAsync(Path(), new { newEmail = "nope" }, UserId);

        Assert.Equal("same_email", (await ProblemAsync(current)).Code);
        Assert.Equal("email_taken", (await ProblemAsync(taken)).Code);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task NewEmailWithin60Seconds_Is429_ThenReplacesTheChallenge()
    {
        var (first, _) = await StartAsync();

        using var early = await PostAsync(Path(), new { newEmail = TestData.NewEmail() }, UserId);
        Assert.Equal(HttpStatusCode.TooManyRequests, early.StatusCode);
        Assert.NotNull(early.Headers.RetryAfter);

        Api.Time.Advance(TimeSpan.FromSeconds(61));
        var (second, _) = await StartAsync();

        Assert.NotEqual(first, second);
        Assert.Equal(EmailChangeConsumedReason.Replaced, (await ChallengeAsync(first)).ConsumedReason);
        using var replaced = await ConfirmAsync(first, "000000");
        Assert.Equal(HttpStatusCode.BadRequest, replaced.StatusCode);
    }

    [Fact]
    public async Task Resend_AfterTheCooldown_IssuesANewCode_AndTheOldOneStopsWorking()
    {
        var (challengeId, newEmail) = await StartAsync();
        var oldCode = Api.Emails.LastCodeFor(newEmail);

        using var early = await PostAsync(Path("/resend"), new { challengeId }, UserId);
        Assert.Equal(HttpStatusCode.TooManyRequests, early.StatusCode);

        Api.Time.Advance(TimeSpan.FromSeconds(61));
        using var resent = await PostAsync(Path("/resend"), new { challengeId }, UserId);
        Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
        var newCode = Api.Emails.LastCodeFor(newEmail);

        if (oldCode != newCode)
        {
            using var stale = await ConfirmAsync(challengeId, oldCode);
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        }

        using var confirmed = await ConfirmAsync(challengeId, newCode);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    [Fact]
    public async Task FifthWrongCode_Is400AttemptsExhausted_ThenEveryCallIs429()
    {
        var (challengeId, newEmail) = await StartAsync();
        var wrong = TestData.WrongCode(Api.Emails.LastCodeFor(newEmail));

        for (var i = 1; i <= 4; i++)
        {
            using var attempt = await ConfirmAsync(challengeId, wrong);
            Assert.Equal("invalid_confirmation", (await ProblemAsync(attempt)).Code);
        }

        using var fifth = await ConfirmAsync(challengeId, wrong);
        Assert.Equal(HttpStatusCode.BadRequest, fifth.StatusCode);
        Assert.Equal("attempts_exhausted", (await ProblemAsync(fifth)).Code);

        using var sixth = await ConfirmAsync(challengeId, Api.Emails.LastCodeFor(newEmail));
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Api.Time.Advance(TimeSpan.FromSeconds(61));
        using var resend = await PostAsync(Path("/resend"), new { challengeId }, UserId);
        Assert.Equal(HttpStatusCode.TooManyRequests, resend.StatusCode);
    }

    [Fact]
    public async Task ExpiredCode_Is400_WithoutCountingAnAttempt()
    {
        var (challengeId, newEmail) = await StartAsync();
        Api.Time.Advance(TimeSpan.FromMinutes(10));

        using var response = await ConfirmAsync(challengeId, Api.Emails.LastCodeFor(newEmail));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (await ChallengeAsync(challengeId)).Attempts);
    }

    [Fact]
    public async Task AddressTakenBeforeConfirmation_Is409_AndClosesTheChallenge()
    {
        var (challengeId, newEmail) = await StartAsync();
        var code = Api.Emails.LastCodeFor(newEmail);
        using (var taken = await PatchAsync(AdminId, newEmail))
        {
            Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        }

        using var response = await ConfirmAsync(challengeId, code);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotEqual(newEmail, await EmailOfAsync(UserId));
        Assert.Equal(EmailChangeConsumedReason.EmailConflict, (await ChallengeAsync(challengeId)).ConsumedReason);
        using var retry = await ConfirmAsync(challengeId, code);
        Assert.Equal("email_conflict", (await ProblemAsync(retry)).Code);
    }

    [Fact]
    public async Task AdminOverride_ClosesTheChallenge_With409()
    {
        var (challengeId, newEmail) = await StartAsync();
        using (var patched = await PatchAsync(UserId, TestData.NewEmail("admin")))
        {
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        }

        using var response = await ConfirmAsync(challengeId, Api.Emails.LastCodeFor(newEmail));

        Assert.Equal("admin_override", (await ProblemAsync(response)).Code);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task SmtpFailure_Is503_WithTheChallengeToResend()
    {
        Api.Emails.Fail = true;

        using var response = await PostAsync(Path(), new { newEmail = TestData.NewEmail() }, UserId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var challengeId = body.RootElement.GetProperty("challengeId").GetGuid();
        Assert.True(body.RootElement.GetProperty("confirmationRequired").GetBoolean());
        Assert.Equal("otp", body.RootElement.GetProperty("method").GetString());
        Assert.True(body.RootElement.GetProperty("retryAfterSeconds").GetInt32() > 0);
        Assert.Null((await ChallengeAsync(challengeId)).ConsumedReason);

        Api.Emails.Fail = false;
        Api.Time.Advance(TimeSpan.FromSeconds(61));
        using var resent = await PostAsync(Path("/resend"), new { challengeId }, UserId);
        Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
    }

    [Fact]
    public async Task AtMostFiveEmailsAnHour()
    {
        var (challengeId, _) = await StartAsync();
        for (var i = 0; i < 4; i++)
        {
            Api.Time.Advance(TimeSpan.FromSeconds(61));
            using var resent = await PostAsync(Path("/resend"), new { challengeId }, UserId);
            Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
        }

        Api.Time.Advance(TimeSpan.FromSeconds(61));
        using var sixth = await PostAsync(Path("/resend"), new { challengeId }, UserId);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal("rate_limited", (await ProblemAsync(sixth)).Code);
        Assert.Equal(5, Api.Emails.Sent.Count);
    }

    [Theory]
    [InlineData("""{"code":"123456"}""")]
    [InlineData("""{"challengeId":"00000000-0000-0000-0000-000000000001","code":"12345"}""")]
    [InlineData("""{"challengeId":"00000000-0000-0000-0000-000000000001","code":"123456","token":"x"}""")]
    public async Task MalformedConfirmation_Is400(string json)
    {
        using var response = await SendContentAsync(
            HttpMethod.Post, Path("/confirm"), new StringContent(json, System.Text.Encoding.UTF8, "application/json"), UserId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BlockedUser_IsRejectedBeforeConfirming()
    {
        var (challengeId, newEmail) = await StartAsync();
        await using (var db = NewDb())
        {
            await db.Users.Where(u => u.Id == UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked));
        }

        using var response = await ConfirmAsync(challengeId, Api.Emails.LastCodeFor(newEmail));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private Task<HttpResponseMessage> PatchAsync(Guid target, string email) =>
        SendAsync(HttpMethod.Patch, $"/users/{target}", new { email }, AdminId);

    private sealed record PendingBody(bool ConfirmationRequired, string Method, Guid ChallengeId, int ExpiresInSeconds, int ResendAfterSeconds);
}

[Collection(PostgresCollection.Name)]
public sealed class EmailChangeMagicLinkTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings { get; } =
        new Dictionary<string, string?> { [EmailChangeOptions.MethodKey] = "magic_link" };

    [Fact]
    public async Task Link_IsConfirmedWithTheTokenFromTheFragment_AndWrongTokensDoNotCount()
    {
        var newEmail = TestData.NewEmail("link");
        using var started = await PostAsync($"/users/{UserId}/email-change", new { newEmail }, UserId);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var link = Api.Emails.LastTo(newEmail).TextBody;
        Assert.Contains("http://localhost:5173/profile/email/confirm#token=", link);
        var token = Api.Emails.LastLoginTokenFor(newEmail);
        var wrong = token[..^4] + (token.EndsWith("AAAA") ? "BBBB" : "AAAA");

        using var rejected = await PostAsync($"/users/{UserId}/email-change/confirm", new { token = wrong }, UserId);
        using var confirmed = await PostAsync($"/users/{UserId}/email-change/confirm", new { token }, UserId);

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        await using var db = NewDb();
        Assert.Equal(0, (await db.EmailChangeChallenges.SingleAsync()).Attempts);
        Assert.Equal(newEmail, (await db.Users.SingleAsync(u => u.Id == UserId)).Email);
    }

    [Fact]
    public async Task ACodeCannotConfirmALinkChallenge()
    {
        using var started = await PostAsync($"/users/{UserId}/email-change", new { newEmail = TestData.NewEmail() }, UserId);
        var challengeId = (await ReadAsync<Dictionary<string, JsonElement>>(started))["challengeId"].GetGuid();

        using var response = await PostAsync($"/users/{UserId}/email-change/confirm", new { challengeId, code = "123456" }, UserId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

[Collection(PostgresCollection.Name)]
public sealed class EmailChangeMissingKeyTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings { get; } =
        new Dictionary<string, string?> { [EmailChangeOptions.HmacKeyKey] = "c2hvcnQ=" };

    [Fact]
    public async Task WithoutAUsableKey_TheInstanceIsNotReady_AndEmailChangeIs503()
    {
        using var ready = await SendAsync(HttpMethod.Get, "/health/ready", anonymous: true);
        using var start = await PostAsync($"/users/{UserId}/email-change", new { newEmail = TestData.NewEmail() }, UserId);
        using var patch = await SendAsync(HttpMethod.Patch, $"/users/{UserId}", new { displayName = "still works" }, UserId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains("c2hvcnQ="));
    }
}

[Collection(PostgresCollection.Name)]
public sealed class EmailChangeSharedKeyTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings { get; } =
        new Dictionary<string, string?> { [EmailChangeOptions.HmacKeyKey] = ApiFactory.JwtAccessSecret };

    [Fact]
    public async Task AKeySharedWithJwt_IsNotReady()
    {
        using var ready = await SendAsync(HttpMethod.Get, "/health/ready", anonymous: true);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }
}
