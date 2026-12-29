using FEDept.BackendCourse.GroupA1.Api.Template.Email;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

internal static class EmailChangeEmails
{
    public static EmailMessage Create(EmailChangeChallenge challenge, string secret, string magicLinkUrl)
    {
        var minutes = (int)EmailChangeChallenge.Ttl.TotalMinutes;
        if (challenge.Method == LoginChallengeMethod.Otp)
        {
            return new EmailMessage(
                challenge.NewEmail,
                "Confirm your new email",
                $"""
                Your email change code: {secret}

                The code expires in {minutes} minutes. If you did not request this change, ignore this email.
                """);
        }

        // The token is in the fragment: it is not sent to any server. The page POSTs it with the session cookie.
        return new EmailMessage(
            challenge.NewEmail,
            "Confirm your new email",
            $"""
            Open the link while signed in to confirm your new email:
            {magicLinkUrl}#token={LoginSecrets.FormatToken(challenge.Id, secret)}

            The link expires in {minutes} minutes and can be used once. If you did not request this change, ignore this email.
            """);
    }
}
