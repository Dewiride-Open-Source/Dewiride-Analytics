using Dewiride.Analytics.Infrastructure.Notifications;
using Dewiride.Analytics.Testing;

namespace Dewiride.Analytics.MailTests;

/// <summary>
/// What the shape every message takes actually produces.
/// </summary>
public sealed class MailTemplateTests
{
    private static readonly Recipient Somebody = new("reader@example.com", "Jagdish");

    /// <summary>The two lines a website is measured with, as the dashboard writes them.</summary>
    private static readonly string[] CodeLines =
    [
        """<script defer src="https://analytics.example.com/dw.js" data-site="0190d1c4-6e7a-7b3e-9f00-5a1c2b3d4e5f"></script>""",
        """<noscript><img src="https://analytics.example.com/collect/pixel.gif?site=0190d1c4-6e7a-7b3e-9f00-5a1c2b3d4e5f" referrerpolicy="no-referrer-when-downgrade" alt="" width="1" height="1" style="position:absolute"></noscript>""",
    ];

    /// <summary>
    /// The plainest message there is: a greeting, a paragraph, and one thing to do.
    /// </summary>
    [Fact]
    public void Plainest_message() =>
        Snapshot.Matches(MailReport.Render(MailTemplate.Compose(
            Somebody,
            "example:1",
            new MailContent
            {
                Subject = "Something happened to your account",
                Preheader = "And here is the short version of it.",
                Paragraphs = ["A sentence about the thing that happened."],
                Action = "Have a look",
                Link = "https://analytics.example.com/app",
            })));

    /// <summary>
    /// A message about figures, which is the shape the allowance notices take.
    /// </summary>
    [Fact]
    public void Message_with_figures_and_small_print() =>
        Snapshot.Matches(MailReport.Render(MailTemplate.Compose(
            Somebody,
            "example:2",
            new MailContent
            {
                Subject = "You have used most of this month's pages",
                Preheader = "417,000 of 500,000 pages. Nothing stops yet.",
                Paragraphs = ["Your websites have been busy. Here is where this month stands."],
                Facts =
                [
                    new MailFact("Pages this month", MailTemplate.Count(417_000)),
                    new MailFact("Included in Growth", MailTemplate.Count(500_000)),
                    new MailFact("Measuring pauses", MailTemplate.Day(new DateTimeOffset(2026, 9, 3, 0, 0, 0, TimeSpan.Zero))),
                ],
                Action = "See where you are",
                Link = "https://analytics.example.com/app/settings/plan",
                Footnotes = ["Nothing changes yet.", "We write once more if you pass it."],
            })));

    /// <summary>
    /// Somebody with no name is greeted by the thing they did give.
    /// </summary>
    [Fact]
    public void Nameless_reader_is_greeted_by_their_address() =>
        new Recipient("reader@example.com", null).Greeting.Should().Be("reader@example.com");

    /// <summary>
    /// A name that is only spaces is the same as no name at all.
    /// </summary>
    [Fact]
    public void Blank_name_is_no_name() =>
        new Recipient("reader@example.com", "   ").Greeting.Should().Be("reader@example.com");

    /// <summary>
    /// Everything a person supplied is escaped before it reaches the HTML.
    /// </summary>
    /// <remarks>
    /// The names in these messages come from whoever typed them — an organisation's name, an
    /// account holder's name — and land in a document a mail client renders. This is the one
    /// failure in the whole file that is a vulnerability rather than a blemish, so it is asserted
    /// directly rather than left to a reviewer noticing it in an approved file.
    /// </remarks>
    [Fact]
    public void Anything_a_person_typed_is_escaped()
    {
        var message = MailTemplate.Compose(
            new Recipient("reader@example.com", "<script>alert(1)</script>"),
            "example:3",
            new MailContent
            {
                Subject = "Join <b>Acme</b> & Co",
                Preheader = "<img src=x onerror=alert(1)>",
                Paragraphs = ["A paragraph with <i>markup</i> in it."],
                Facts = [new MailFact("<th>", "<td>")],
                Code = ["<noscript><iframe src=x></iframe></noscript>"],
                Action = "Press <this>",
                Link = "https://analytics.example.com/app?a=1&b=2",
                Footnotes = ["<footer>"],
            });

        // What matters is that no tag survives as a tag. An attribute name can appear inside
        // escaped text — "&lt;img src=x onerror=alert(1)&gt;" contains the characters and is inert
        // — so the assertion is about the angle brackets, which are the whole of the difference.
        message.Html.Should().NotContain("<script>");
        message.Html.Should().NotContain("<img");
        message.Html.Should().NotContain("<b>Acme</b>");
        message.Html.Should().NotContain("<i>markup</i>");
        message.Html.Should().NotContain("<th>");
        message.Html.Should().NotContain("<footer>");
        message.Html.Should().NotContain("<noscript>");
        message.Html.Should().NotContain("<iframe");
        message.Html.Should().Contain("&lt;script&gt;");
        message.Html.Should().Contain("a=1&amp;b=2");
    }

    /// <summary>
    /// A message carrying lines to paste, which is the shape a welcome with a tracking code takes.
    /// </summary>
    [Fact]
    public void Message_with_lines_to_copy() =>
        Snapshot.Matches(MailReport.Render(MailTemplate.Compose(
            Somebody,
            "example:5",
            new MailContent
            {
                Subject = "Start measuring example.com",
                Preheader = "Two lines on your website, and the visits start arriving.",
                Paragraphs = ["Paste these two lines into example.com once."],
                Code = CodeLines,
                Action = "Open your dashboard",
                Link = "https://analytics.example.com/app",
                Footnotes = ["On WordPress, our plugin adds them for you."],
            })));

    /// <summary>
    /// The lines reach a plain-text reader exactly as written, each on a line of its own.
    /// </summary>
    /// <remarks>
    /// Asserted directly rather than left to the approved file, because the failure is invisible in
    /// it: a margin in front of a line reads as tidy layout and is copied into somebody's website.
    /// </remarks>
    [Fact]
    public void Lines_to_copy_reach_plain_text_exactly_as_written()
    {
        var message = MailTemplate.Compose(
            Somebody,
            "example:6",
            new MailContent
            {
                Subject = "Anything",
                Preheader = "Anything.",
                Paragraphs = ["Anything."],
                Code = CodeLines,
                Action = "Go",
                Link = "https://analytics.example.com/app",
            });

        var lines = message.PlainText.Split(Environment.NewLine);

        lines.Should().ContainInConsecutiveOrder(CodeLines);
        message.Html.Should().Contain(
            "&lt;script defer src=&quot;https://analytics.example.com/dw.js&quot;");
    }

    /// <summary>A message with nothing to copy has no panel for it.</summary>
    [Fact]
    public void A_message_with_nothing_to_copy_has_no_panel_for_it() =>
        MailTemplate.Compose(
                Somebody,
                "example:7",
                new MailContent
                {
                    Subject = "Anything",
                    Preheader = "Anything.",
                    Paragraphs = ["Anything."],
                    Action = "Go",
                    Link = "https://analytics.example.com/app",
                })
            .Html.Should().NotContain("class=\"dw-panel-pad dw-code\"");

    /// <summary>
    /// The subject a reader sees is the subject the message was composed with.
    /// </summary>
    [Fact]
    public void Subject_travels_unescaped_on_the_message_itself()
    {
        var message = MailTemplate.Compose(
            Somebody,
            "example:4",
            new MailContent
            {
                Subject = "Join Acme & Co",
                Preheader = "Anything.",
                Paragraphs = ["Anything."],
                Action = "Go",
                Link = "https://analytics.example.com/app",
            });

        // Escaping belongs to the HTML body alone. A subject line is not markup, and a mail client
        // shown an escaped one displays the escape rather than the ampersand.
        message.Subject.Should().Be("Join Acme & Co");
        message.PlainText.Should().Contain("Join Acme & Co");
    }

    /// <summary>
    /// The footer names where the button actually goes.
    /// </summary>
    /// <remarks>
    /// Taken from the link rather than from a setting, so the two cannot disagree. A message whose
    /// footer names one installation and whose button leads to another is the shape of every
    /// phishing message ever written.
    /// </remarks>
    [Fact]
    public void Footer_names_the_host_the_button_leads_to()
    {
        var message = MailTemplate.Compose(
            Somebody,
            "example:5",
            new MailContent
            {
                Subject = "Anything",
                Preheader = "Anything.",
                Paragraphs = ["Anything."],
                Action = "Go",
                Link = "https://analytics.dewiride.org/app/sign-in",
            });

        message.Html.Should().Contain("analytics.dewiride.org");
        message.PlainText.Should().Contain("analytics.dewiride.org");
    }

    /// <summary>
    /// A count is grouped the way somebody reads one.
    /// </summary>
    [Fact]
    public void Counts_are_grouped() => MailTemplate.Count(1_234_567).Should().Be("1,234,567");

    /// <summary>
    /// A date is the day, without a time nobody needs.
    /// </summary>
    [Fact]
    public void Days_carry_no_time() =>
        MailTemplate.Day(new DateTimeOffset(2026, 9, 3, 14, 22, 0, TimeSpan.Zero))
            .Should()
            .Be("3 September");

    /// <summary>
    /// A moment late in the evening in Greenwich is already tomorrow in India and still this morning
    /// in Hawaii, and the date a message names is the one the reader's own calendar shows.
    /// </summary>
    [Theory]
    [InlineData("Asia/Kolkata", "20 October")]
    [InlineData("UTC", "19 October")]
    [InlineData("Pacific/Honolulu", "19 October")]
    public void A_day_falls_where_its_zone_says(string timeZoneId, string expected) =>
        MailTemplate.Day(new DateTimeOffset(2026, 10, 19, 18, 58, 0, TimeSpan.Zero), timeZoneId)
            .Should()
            .Be(expected);

    /// <summary>
    /// A message reporting on several things, each in a part of its own, that is sent on a
    /// schedule and says how to stop it — the shape a weekly summary takes.
    /// </summary>
    [Fact]
    public void Message_with_sections_and_a_way_to_stop_it() =>
        Snapshot.Matches(MailReport.Render(MailTemplate.Compose(Somebody, "example:8", Report())));

    /// <summary>
    /// A scheduled message carries the pair of headers that lets a mail client offer its own button
    /// for stopping it, exactly as RFC 8058 spells them.
    /// </summary>
    [Fact]
    public void A_scheduled_message_carries_what_a_mail_client_needs_to_stop_it()
    {
        var message = MailTemplate.Compose(Somebody, "example:9", Report());

        message.Headers.Should().HaveCount(2);
        message.Headers["List-Unsubscribe"]
            .Should().Be("<https://analytics.example.com/api/email/weekly-summary/stop?token=abc>");
        message.Headers["List-Unsubscribe-Post"].Should().Be("List-Unsubscribe=One-Click");
    }

    /// <summary>
    /// The pair is left off where the address it would name is not https: a client given anything
    /// else ignores it or shows a button that cannot work, while the link in the message still does.
    /// </summary>
    [Theory]
    [InlineData("/api/email/weekly-summary/stop?token=abc")]
    [InlineData("http://analytics.example.com/api/email/weekly-summary/stop?token=abc")]
    public void A_way_to_stop_that_is_not_https_adds_no_headers(string oneClick)
    {
        var content = Report() with
        {
            Stop = new MailStop("You get this every Monday.", "Stop these emails", "/app/emails/stop", oneClick),
        };

        MailTemplate.Compose(Somebody, "example:10", content).Headers.Should().BeEmpty();
    }

    /// <summary>A message answering something the reader did carries no headers of its own.</summary>
    [Fact]
    public void A_message_nobody_can_stop_carries_no_headers() =>
        MailTemplate.Compose(
                Somebody,
                "example:11",
                new MailContent
                {
                    Subject = "Anything",
                    Preheader = "Anything.",
                    Paragraphs = ["Anything."],
                    Action = "Go",
                    Link = "https://analytics.example.com/app",
                })
            .Headers.Should().BeEmpty();

    /// <summary>
    /// Everything inside a part is escaped too. The names in its lists are the addresses of pages and
    /// of the websites visitors came from, which whoever sent the traffic wrote.
    /// </summary>
    [Fact]
    public void Anything_inside_a_part_is_escaped()
    {
        var message = MailTemplate.Compose(
            Somebody,
            "example:12",
            Report() with
            {
                Sections =
                [
                    new MailSection
                    {
                        Heading = "<h1>site</h1>",
                        Caption = "<em>week</em>",
                        Figures = [new MailFigure("<b>Visitors</b>", "<i>1</i>", "<u>Up</u>")],
                        Bars = new MailBars("<s>caption</s>", [new MailBar("<q>Mon</q>", 1)]),
                        Rankings = [new MailRanking("<dl>pages</dl>", [new MailFact("/<script>alert(1)</script>", "1")])],
                        Notes = ["<marquee>note</marquee>"],
                    },
                ],
            });

        foreach (var tag in new[] { "<h1>", "<em>", "<b>", "<i>", "<u>", "<s>", "<q>", "<dl>", "<script>", "<marquee>" })
        {
            message.Html.Should().NotContain(tag);
        }

        message.Html.Should().Contain("/&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    /// <summary>
    /// A bar's figure is written whatever its height, and a part with nothing in it is a hairline
    /// rather than no bar, so a quiet day reads as quiet rather than as missing.
    /// </summary>
    [Fact]
    public void Every_bar_carries_its_figure_and_an_empty_one_is_still_drawn()
    {
        var message = MailTemplate.Compose(
            Somebody,
            "example:13",
            Report() with
            {
                Sections =
                [
                    new MailSection
                    {
                        Heading = "example.com",
                        Bars = new MailBars("Visitors each day", [new MailBar("Mon", 1_250), new MailBar("Tue", 0)]),
                    },
                ],
            });

        message.Html.Should().Contain(">1,250</div>");
        message.Html.Should().Contain(">0</div>");
        message.Html.Should().Contain("class=\"dw-rule-fill\"");
        message.Html.Should().Contain("height=\"72\"");
        message.PlainText.Should().Contain("  Mon   1,250");
        message.PlainText.Should().Contain("  Tue   0");
    }

    /// <summary>A report on two websites, of the kind a weekly summary carries.</summary>
    private static MailContent Report() =>
        new()
        {
            Subject = "Your week: 1,234 visitors, up 12%",
            Preheader = "7–13 December on example.com and docs.example.com.",
            Paragraphs = ["Here is how your websites did last week, beside the week before."],
            Sections =
            [
                new MailSection
                {
                    Heading = "example.com",
                    Caption = "Monday 7 to Sunday 13 December",
                    Figures =
                    [
                        new MailFigure("Visitors", MailTemplate.Count(1_034), "Up 12%"),
                        new MailFigure("Visits", MailTemplate.Count(1_310), "Up 9%"),
                        new MailFigure("Page views", MailTemplate.Count(2_655), "Down 4%"),
                    ],
                    Bars = new MailBars(
                        "Visitors each day",
                        [
                            new MailBar("Mon", 160), new MailBar("Tue", 182), new MailBar("Wed", 171),
                            new MailBar("Thu", 205), new MailBar("Fri", 148), new MailBar("Sat", 82),
                            new MailBar("Sun", 86),
                        ]),
                    Rankings =
                    [
                        new MailRanking(
                            "Most viewed pages",
                            [new MailFact("/", "640"), new MailFact("/blog/measuring-what-matters", "412")]),
                        new MailRanking(
                            "Where visitors came from",
                            [new MailFact("Google Search", "702"), new MailFact("Came straight here", "201")]),
                    ],
                },
                new MailSection
                {
                    Heading = "docs.example.com",
                    Caption = "Monday 7 to Sunday 13 December",
                    Figures = [new MailFigure("Visitors", MailTemplate.Count(200), "Up from none")],
                    Notes = ["Nothing reached docs.example.com the week before."],
                },
            ],
            Action = "Open your dashboard",
            Link = "https://analytics.example.com/app?period=2026-12-07..2026-12-13",
            Stop = new MailStop(
                "You get this summary every Monday.",
                "Stop these weekly emails",
                "https://analytics.example.com/app/emails/stop?token=abc",
                "https://analytics.example.com/api/email/weekly-summary/stop?token=abc"),
        };
}
