using Dewiride.Analytics.Application.Notifications;
using Dewiride.Analytics.Infrastructure.Notifications;

namespace Dewiride.Analytics.MailTests;

/// <summary>
/// What a mail server is handed, which no approved report shows.
/// </summary>
public sealed class SmtpEmailSenderTests
{
    /// <summary>
    /// A message's own headers reach the mail server exactly as written. A mail client offers its
    /// own button for stopping a scheduled message only when both arrive unchanged.
    /// </summary>
    [Fact]
    public void A_message_s_own_headers_reach_the_mail_server_unchanged()
    {
        const string OneClick = "<https://analytics.example.com/api/email/weekly-summary/stop?token=abc>";

        var message = new EmailMessage("reader@example.com", "Jagdish", "Your week", "Text", "<p>Text</p>", "key")
        {
            Headers = new Dictionary<string, string>
            {
                ["List-Unsubscribe"] = OneClick,
                ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
            },
        };

        using var composed = SmtpEmailSender.Compose(message, new EmailOptions { FromAddress = "noreply@example.com" });

        composed.Headers["List-Unsubscribe"].Should().Be(OneClick);
        composed.Headers["List-Unsubscribe-Post"].Should().Be("List-Unsubscribe=One-Click");
    }

    /// <summary>A message carrying none is handed over with none added.</summary>
    [Fact]
    public void A_message_with_no_headers_of_its_own_is_handed_over_with_none()
    {
        var message = new EmailMessage("reader@example.com", null, "Subject", "Text", "<p>Text</p>", "key");

        using var composed = SmtpEmailSender.Compose(message, new EmailOptions { FromAddress = "noreply@example.com" });

        composed.Headers.Contains("List-Unsubscribe").Should().BeFalse();
        composed.Headers.Contains("List-Unsubscribe-Post").Should().BeFalse();
    }
}
