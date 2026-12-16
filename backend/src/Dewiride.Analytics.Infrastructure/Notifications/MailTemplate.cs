using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using Dewiride.Analytics.Application.Notifications;

namespace Dewiride.Analytics.Infrastructure.Notifications;

/// <summary>
/// The shape every message this product sends takes.
/// </summary>
/// <remarks>
/// <para>
/// The product's mark, a heading, a short paragraph or two, the figures if there are figures, one
/// thing to do, and the small print under it. Every message leaving here is about somebody's
/// account, and giving them one shape means a reader recognises the next one before they have read
/// it — which is most of what stops a genuine message being taken for a forgery.
/// </para>
/// <para>
/// Both forms are written from the same description. Composing them separately is how the plain
/// text quietly stops matching the HTML, and the plain text is what a reader whose client refuses
/// HTML actually sees.
/// </para>
/// <para>
/// English only, and composed here rather than taken from the interface's catalogues: nothing is
/// rendering this in a browser, so there is no reader whose language could be known. Everything
/// that came from a person is escaped before it reaches the HTML form.
/// </para>
/// <para>
/// The arrangement is tables with the styling written onto the elements, because a mail client may
/// strip a stylesheet and lay out a page of divs however it likes. The stylesheet that is included
/// only ever improves a message that is already correct without it.
/// </para>
/// </remarks>
public static class MailTemplate
{
    /// <summary>What the product calls itself in the messages it sends.</summary>
    public const string ProductName = "Dewiride Analytics";

    private const string BodyFont =
        "-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    private const string FigureFont = "SFMono-Regular,Consolas,'Liberation Mono',Menlo,monospace";

    /// <summary>How tall the busiest bar is drawn, in pixels.</summary>
    private const int TallestBar = 72;

    /// <summary>
    /// Writes one message in both forms.
    /// </summary>
    /// <param name="to">Who it goes to.</param>
    /// <param name="idempotencyKey">
    /// What makes this message the same message if it is composed twice. Derived from the thing the
    /// message is about — the token being sent, the invitation being offered, the month being
    /// reported on — so that a pass which fails after sending and runs again does not send a second
    /// copy. The mailbox is folded in here, so that the same thing announced to two people is two
    /// messages: whatever delivers them treats one key as one message, and would otherwise hand the
    /// second person the first person's answer, or nothing.
    /// </param>
    /// <param name="content">What it says.</param>
    /// <returns>The message.</returns>
    public static EmailMessage Compose(Recipient to, string idempotencyKey, MailContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return new EmailMessage(
            to.Address,
            to.Greeting,
            content.Subject,
            PlainText(to, content),
            Page(to, content),
            MailKeys.ForRecipient(idempotencyKey, to.Address))
        {
            Headers = StopHeaders(content.Stop),
        };
    }

    /// <summary>
    /// The two headers that let a mail client offer its own button for stopping a scheduled message.
    /// </summary>
    /// <remarks>
    /// As RFC 8058 describes them: one https address, and the line saying that a single post to it
    /// is all stopping takes. Left off where the address is not https — an installation with no
    /// published address writes its links relative to wherever it is opened — because a client
    /// given anything else either ignores the pair or shows a button that cannot work; the link in
    /// the message itself still works either way.
    /// </remarks>
    private static ReadOnlyDictionary<string, string> StopHeaders(MailStop? stop)
    {
        if (stop is null
            || !Uri.TryCreate(stop.OneClick, UriKind.Absolute, out var address)
            || address.Scheme != Uri.UriSchemeHttps)
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["List-Unsubscribe"] = $"<{address.AbsoluteUri}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        }.AsReadOnly();
    }

    /// <summary>
    /// A count as somebody reads it rather than as it is stored.
    /// </summary>
    /// <remarks>
    /// Grouped in the way the larger part of the world reads a number. Every message here is in
    /// English and there is no reader whose conventions could be known, so one form is chosen and
    /// used consistently rather than guessed at.
    /// </remarks>
    /// <param name="value">The count.</param>
    /// <returns>The count, written out.</returns>
    public static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A date somebody can act on, without a time nobody needs.</summary>
    /// <param name="instant">The moment.</param>
    /// <returns>The day it falls on.</returns>
    public static string Day(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("d MMMM", CultureInfo.InvariantCulture);

    /// <summary>
    /// A date somebody can act on, on the calendar of the place it is about.
    /// </summary>
    /// <remarks>
    /// For a date the reader's own screens show in a particular zone. An instant a little before
    /// midnight in one zone is already the next day in another, and a message naming a different
    /// day from the screen it links to is read as one of the two being wrong.
    /// </remarks>
    /// <param name="instant">The moment.</param>
    /// <param name="timeZoneId">The zone whose calendar it is written on, as the system names it.</param>
    /// <returns>The day it falls on there.</returns>
    /// <exception cref="TimeZoneNotFoundException">The system knows no zone by that name.</exception>
    public static string Day(DateTimeOffset instant, string timeZoneId) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId))
            .ToString("d MMMM", CultureInfo.InvariantCulture);

    /// <summary>
    /// The message for a mailbox that shows plain text, or a reader who prefers it.
    /// </summary>
    /// <remarks>
    /// Not a stripped copy of the HTML but the same description written out: the heading underlined
    /// the way a plain-text message has always marked one, the figures aligned in a block, and the
    /// link on a line of its own where it can be copied without picking up punctuation.
    /// </remarks>
    private static string PlainText(Recipient to, MailContent content)
    {
        var lines = new List<string>
        {
            content.Subject,
            new('=', content.Subject.Length),
            string.Empty,
            $"Hi {to.Greeting},",
        };

        foreach (var paragraph in content.Paragraphs)
        {
            lines.Add(string.Empty);
            lines.Add(paragraph);
        }

        AppendCode(lines, content.Code);
        AppendFacts(lines, content.Facts);
        AppendSections(lines, content.Sections);

        lines.Add(string.Empty);
        lines.Add($"{content.Action}:");
        lines.Add(content.Link);

        foreach (var footnote in content.Footnotes)
        {
            lines.Add(string.Empty);
            lines.Add(footnote);
        }

        lines.Add(string.Empty);
        lines.Add("--");
        lines.Add($"{ProductName} · {Host(content.Link)}");
        lines.Add($"Sent to {to.Address} about the account it is used for.");

        if (content.Stop is { } stop)
        {
            lines.Add(stop.Reason);
            lines.Add($"{stop.Action}: {stop.Link}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// The lines to copy, each on a line of its own and with nothing added in front of it.
    /// </summary>
    /// <remarks>
    /// Not indented as the figures are. Whatever is put before a line here is copied with it, and a
    /// line pasted with a margin it never had is not the line it was.
    /// </remarks>
    private static void AppendCode(List<string> lines, IReadOnlyList<string> code)
    {
        if (code.Count == 0)
        {
            return;
        }

        lines.Add(string.Empty);
        lines.AddRange(code);
    }

    /// <summary>The figures, with their names padded so the values line up under one another.</summary>
    private static void AppendFacts(List<string> lines, IReadOnlyList<MailFact> facts)
    {
        if (facts.Count == 0)
        {
            return;
        }

        lines.Add(string.Empty);
        lines.AddRange(Aligned(facts));
    }

    /// <summary>
    /// Each part of the message under its heading, underlined the way a plain-text message marks
    /// one, with its figures, its bars written as figures, its lists and its notes.
    /// </summary>
    private static void AppendSections(List<string> lines, IReadOnlyList<MailSection> sections)
    {
        foreach (var section in sections)
        {
            lines.Add(string.Empty);
            lines.Add(section.Heading);
            lines.Add(new string('-', section.Heading.Length));

            if (section.Caption is { } caption)
            {
                lines.Add(caption);
            }

            AppendFigures(lines, section.Figures);
            AppendBars(lines, section.Bars);

            foreach (var ranking in section.Rankings.Where(ranking => ranking.Rows.Count > 0))
            {
                lines.Add(string.Empty);
                lines.Add(ranking.Title);
                lines.AddRange(Aligned(ranking.Rows));
            }

            foreach (var note in section.Notes)
            {
                lines.Add(string.Empty);
                lines.Add(note);
            }
        }
    }

    /// <summary>The headline figures, their values lined up on the right and the change after them.</summary>
    private static void AppendFigures(List<string> lines, IReadOnlyList<MailFigure> figures)
    {
        if (figures.Count == 0)
        {
            return;
        }

        var labels = figures.Max(figure => figure.Label.Length);
        var values = figures.Max(figure => figure.Value.Length);

        lines.Add(string.Empty);
        lines.AddRange(figures.Select(figure =>
            $"  {figure.Label.PadRight(labels)}   {figure.Value.PadLeft(values)}{Suffix(figure.Change)}"));

        static string Suffix(string? change) => change is null ? string.Empty : $"   {change}";
    }

    /// <summary>
    /// The bars as what they are: a figure for each part of the stretch, under the caption saying
    /// what is counted.
    /// </summary>
    private static void AppendBars(List<string> lines, MailBars? bars)
    {
        if (bars is null || bars.Bars.Count == 0)
        {
            return;
        }

        lines.Add(string.Empty);
        lines.Add(bars.Caption);
        lines.AddRange(Aligned([.. bars.Bars.Select(bar => new MailFact(bar.Label, Count(bar.Value)))]));
    }

    /// <summary>Rows of names and figures, the names padded so the figures line up.</summary>
    private static IEnumerable<string> Aligned(IReadOnlyList<MailFact> rows)
    {
        var width = rows.Max(row => row.Label.Length);

        return rows.Select(row => $"  {row.Label.PadRight(width)}   {row.Value}");
    }

    /// <summary>The same message for a mailbox that shows HTML.</summary>
    private static string Page(Recipient to, MailContent content)
    {
        var link = WebUtility.HtmlEncode(content.Link);
        var subject = WebUtility.HtmlEncode(content.Subject);

        return $"""
            <!doctype html>
            <html lang="en" xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="x-apple-disable-message-reformatting">
            <meta name="color-scheme" content="light dark">
            <meta name="supported-color-schemes" content="light dark">
            <title>{subject}</title>
            <!--[if mso]><xml><o:OfficeDocumentSettings><o:PixelsPerInch>96</o:PixelsPerInch></o:OfficeDocumentSettings></xml><![endif]-->
            <style>{MailStyles.Sheet}</style>
            </head>
            <body class="dw-page" style="margin:0;padding:0;width:100%;background:{MailPalette.Page};font-family:{BodyFont};">
            {Preheader(content.Preheader)}
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" class="dw-page" style="background:{MailPalette.Page};">
              <tr><td align="center" style="padding:32px 12px 40px;">
                <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="600" class="dw-shell" style="width:600px;max-width:600px;">
                  <tr><td style="padding:0 8px 16px;">
                    <span class="dw-mark" style="font-family:{BodyFont};font-size:15px;font-weight:700;letter-spacing:0.02em;color:{MailPalette.AccentText};">{ProductName}</span>
                  </td></tr>
                  <tr><td class="dw-card" style="background:{MailPalette.Surface};border:1px solid {MailPalette.Border};border-radius:14px;box-shadow:{MailPalette.CardShadow};">
                    <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%">
                      <tr><td class="dw-pad" style="padding:36px 40px 40px;">
                        <h1 class="dw-heading" style="margin:0 0 20px;font-family:{BodyFont};font-size:25px;line-height:33px;font-weight:600;letter-spacing:-0.02em;color:{MailPalette.Text};">{subject}</h1>
                        <p class="dw-text" style="margin:0 0 18px;font-family:{BodyFont};font-size:16px;line-height:25px;color:{MailPalette.Text};">Hi {WebUtility.HtmlEncode(to.Greeting)},</p>
                        {Paragraphs(content.Paragraphs)}
                        {CodeBlock(content.Code)}
                        {FactRows(content.Facts)}{Sections(content.Sections)}
                        {Button(content.Action, link)}
                        <p class="dw-subtle" style="margin:0;font-family:{BodyFont};font-size:13px;line-height:21px;color:{MailPalette.Subtle};word-break:break-word;overflow-wrap:anywhere;">Or copy this into your browser:<br><a href="{link}" class="dw-link" style="color:{MailPalette.AccentText};text-decoration:underline;">{link}</a></p>
                        {Footnotes(content.Footnotes)}
                      </td></tr>
                    </table>
                  </td></tr>
                  <tr><td style="padding:20px 8px 0;">
                    <p class="dw-subtle" style="margin:0 0 4px;font-family:{BodyFont};font-size:12px;line-height:19px;color:{MailPalette.Subtle};">{ProductName} · {WebUtility.HtmlEncode(Host(content.Link))}</p>
                    <p class="dw-subtle" style="margin:0;font-family:{BodyFont};font-size:12px;line-height:19px;color:{MailPalette.Subtle};">Sent to {WebUtility.HtmlEncode(to.Address)} about the account it is used for.</p>{StopLine(content.Stop)}
                  </td></tr>
                </table>
              </td></tr>
            </table>
            </body>
            </html>
            """;
    }

    /// <summary>
    /// The line an inbox shows beside the subject.
    /// </summary>
    /// <remarks>
    /// Hidden, then padded with enough invisible characters that the client stops before it reaches
    /// the greeting. Without the padding the preview reads "…Hi Jagdish, Someone asked to reset",
    /// which is the default this exists to replace.
    /// </remarks>
    private static string Preheader(string text)
    {
        var padding = string.Concat(Enumerable.Repeat("&#8199;&#65279;", 40));

        return $"""<div style="display:none;font-size:1px;line-height:1px;max-height:0;max-width:0;opacity:0;overflow:hidden;mso-hide:all;">{WebUtility.HtmlEncode(text)}{padding}</div>""";
    }

    private static string Paragraphs(IReadOnlyList<string> paragraphs) =>
        string.Concat(paragraphs.Select(paragraph =>
            $"""<p class="dw-text" style="margin:0 0 18px;font-family:{BodyFont};font-size:16px;line-height:25px;color:{MailPalette.Text};">{WebUtility.HtmlEncode(paragraph)}</p>"""));

    /// <summary>
    /// The lines to copy, on a panel of their own in the face the figures are set in.
    /// </summary>
    /// <remarks>
    /// Each line ends with a break rather than being left to wrap where a sentence would, and a line
    /// longer than a phone is wide may break anywhere — a wrap on the screen is not copied with the
    /// text, so the line pasted is the line written. Escaped like everything else, because a line of
    /// markup shown here is text to read, not markup for the client to act on.
    /// </remarks>
    private static string CodeBlock(IReadOnlyList<string> code)
    {
        if (code.Count == 0)
        {
            return string.Empty;
        }

        var lines = string.Join("<br>", code.Select(WebUtility.HtmlEncode));

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" class="dw-panel" style="margin:4px 0 24px;background:{MailPalette.Panel};border:1px solid {MailPalette.Border};border-radius:12px;">
            <tr><td class="dw-panel-pad dw-code" style="padding:14px 20px;font-family:{FigureFont};font-size:13px;line-height:21px;color:{MailPalette.Text};word-break:break-all;overflow-wrap:anywhere;">{lines}</td></tr>
            </table>
            """;
    }

    /// <summary>
    /// The figures the message is about, in a block a reader can find without reading.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Set in a monospaced face and aligned right, so that two figures under one another line up on
    /// their digits. A column of numbers that does not line up is read as a list of unrelated
    /// things.
    /// </para>
    /// <para>
    /// On a panel of its own rather than loose on the card, so that the figures read as the one
    /// thing the message is reporting. It is also the third surface in a message that otherwise has
    /// two, which is what keeps a page of text from reading as a single flat sheet.
    /// </para>
    /// </remarks>
    private static string FactRows(IReadOnlyList<MailFact> facts)
    {
        if (facts.Count == 0)
        {
            return string.Empty;
        }

        var rows = string.Concat(facts.Select(FactRow));

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" class="dw-panel" style="margin:4px 0 28px;background:{MailPalette.Panel};border:1px solid {MailPalette.Border};border-radius:12px;">
            <tr><td class="dw-panel-pad" style="padding:6px 20px;">
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%">{rows}</table>
            </td></tr>
            </table>
            """;
    }

    private static string FactRow(MailFact fact, int index)
    {
        var rule = index == 0 ? string.Empty : $"border-top:1px solid {MailPalette.Border};";

        return $"""
            <tr>
            <td class="dw-muted dw-rule" style="{rule}padding:11px 0;font-family:{BodyFont};font-size:14px;line-height:21px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(fact.Label)}</td>
            <td class="dw-figure dw-rule" align="right" style="{rule}padding:11px 0;font-family:{FigureFont};font-size:14px;line-height:21px;font-weight:600;color:{MailPalette.Text};white-space:nowrap;">{WebUtility.HtmlEncode(fact.Value)}</td>
            </tr>
            """;
    }

    /// <summary>The parts of the message that each report on one thing, one after another.</summary>
    private static string Sections(IReadOnlyList<MailSection> sections) =>
        string.Concat(sections.Select(Section));

    /// <summary>
    /// One part, below a hairline, under a heading of its own.
    /// </summary>
    /// <remarks>
    /// The heading is the size of a line somebody scans for rather than of the message's own title,
    /// so that the part a reader cares about is found by running an eye down the message — which is
    /// how a message reporting on several websites is read.
    /// </remarks>
    private static string Section(MailSection section)
    {
        var caption = section.Caption is null
            ? string.Empty
            : $"""<p class="dw-muted" style="margin:0 0 16px;font-family:{BodyFont};font-size:14px;line-height:21px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(section.Caption)}</p>""";

        var headingGap = section.Caption is null ? "16px" : "4px";

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="margin:6px 0 8px;">
            <tr><td class="dw-rule" style="border-top:1px solid {MailPalette.Border};padding:26px 0 0;">
            <h2 class="dw-subheading" style="margin:0 0 {headingGap};font-family:{BodyFont};font-size:19px;line-height:27px;font-weight:600;letter-spacing:-0.01em;color:{MailPalette.Text};word-break:break-word;overflow-wrap:anywhere;">{WebUtility.HtmlEncode(section.Heading)}</h2>
            {caption}{Figures(section.Figures)}{BarRow(section.Bars)}{string.Concat(section.Rankings.Select(Ranking))}{Notes(section.Notes)}
            </td></tr>
            </table>
            """;
    }

    /// <summary>
    /// The headline figures side by side on one panel, each with how it moved beneath it.
    /// </summary>
    /// <remarks>
    /// Side by side rather than in rows, because these are read together — three figures about one
    /// week — and a row of them is taken in at a glance where a column has to be read down.
    /// </remarks>
    private static string Figures(IReadOnlyList<MailFigure> figures)
    {
        if (figures.Count == 0)
        {
            return string.Empty;
        }

        var width = 100 / figures.Count;
        var cells = string.Concat(figures.Select((figure, index) => FigureCell(figure, index, width)));

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" class="dw-panel" style="margin:0 0 22px;background:{MailPalette.Panel};border:1px solid {MailPalette.Border};border-radius:12px;">
            <tr>{cells}</tr>
            </table>
            """;
    }

    private static string FigureCell(MailFigure figure, int index, int width)
    {
        var rule = index == 0 ? string.Empty : $"border-left:1px solid {MailPalette.Border};";

        var change = figure.Change is null
            ? string.Empty
            : $"""<div class="dw-muted" style="font-family:{BodyFont};font-size:13px;line-height:19px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(figure.Change)}</div>""";

        return $"""
            <td class="dw-figure-cell dw-rule" width="{width}%" valign="top" style="{rule}padding:14px 16px;">
            <div class="dw-muted" style="font-family:{BodyFont};font-size:13px;line-height:19px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(figure.Label)}</div>
            <div class="dw-figure-lead" style="font-family:{FigureFont};font-size:22px;line-height:30px;font-weight:600;color:{MailPalette.Text};white-space:nowrap;">{WebUtility.HtmlEncode(figure.Value)}</div>
            {change}
            </td>
            """;
    }

    /// <summary>
    /// The bars, each with its figure above it and its name below, standing on one line.
    /// </summary>
    /// <remarks>
    /// Table cells with a height and a fill, because that is the one way of drawing a bar that every
    /// mail client keeps — an image may be blocked, and a box drawn any other way is dropped by the
    /// clients that lay a message out with Word. A part with nothing in it is a hairline rather than
    /// no bar at all, so a quiet day reads as quiet rather than as missing.
    /// </remarks>
    private static string BarRow(MailBars? bars)
    {
        if (bars is null || bars.Bars.Count == 0)
        {
            return string.Empty;
        }

        var highest = bars.Bars.Max(bar => bar.Value);
        var width = 100 / bars.Bars.Count;
        var cells = string.Concat(bars.Bars.Select(bar => BarCell(bar, highest, width)));

        return $"""
            <p class="dw-muted" style="margin:0 0 10px;font-family:{BodyFont};font-size:13px;line-height:19px;font-weight:600;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(bars.Caption)}</p>
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="margin:0 0 24px;">
            <tr>{cells}</tr>
            </table>
            """;
    }

    private static string BarCell(MailBar bar, long highest, int width)
    {
        var height = bar.Value <= 0 || highest <= 0
            ? 0
            : Math.Max(3, (int)Math.Round(TallestBar * (double)bar.Value / highest));

        var fill = height == 0
            ? $"""<td class="dw-rule-fill" height="2" style="height:2px;line-height:2px;font-size:0;background:{MailPalette.Border};">&nbsp;</td>"""
            : $"""<td class="dw-bar" height="{height}" style="height:{height}px;line-height:{height}px;font-size:0;background:{MailPalette.Accent};border-radius:4px 4px 0 0;">&nbsp;</td>""";

        return $"""
            <td class="dw-bar-cell" width="{width}%" align="center" valign="bottom" style="padding:0 3px;">
            <div class="dw-subtle" style="font-family:{FigureFont};font-size:11px;line-height:16px;color:{MailPalette.Subtle};white-space:nowrap;">{Count(bar.Value)}</div>
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="margin-top:4px;"><tr>{fill}</tr></table>
            <div class="dw-muted" style="padding-top:6px;font-family:{BodyFont};font-size:12px;line-height:18px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(bar.Label)}</div>
            </td>
            """;
    }

    /// <summary>
    /// A short list under its title, each name with its figure at the far end of the line.
    /// </summary>
    /// <remarks>
    /// A name may be long and unbroken — the address of a page is — so it may break anywhere rather
    /// than push its figure off the edge of a phone.
    /// </remarks>
    private static string Ranking(MailRanking ranking)
    {
        if (ranking.Rows.Count == 0)
        {
            return string.Empty;
        }

        var rows = string.Concat(ranking.Rows.Select(RankingRow));

        return $"""
            <p class="dw-muted" style="margin:0 0 4px;font-family:{BodyFont};font-size:13px;line-height:19px;font-weight:600;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(ranking.Title)}</p>
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="margin:0 0 22px;">{rows}</table>
            """;
    }

    private static string RankingRow(MailFact row, int index)
    {
        var rule = index == 0 ? string.Empty : $"border-top:1px solid {MailPalette.Border};";

        return $"""
            <tr>
            <td class="dw-text dw-rule" style="{rule}padding:8px 14px 8px 0;font-family:{BodyFont};font-size:14px;line-height:21px;color:{MailPalette.Text};word-break:break-word;overflow-wrap:anywhere;">{WebUtility.HtmlEncode(row.Label)}</td>
            <td class="dw-figure dw-rule" align="right" valign="top" style="{rule}padding:8px 0;font-family:{FigureFont};font-size:14px;line-height:21px;font-weight:600;color:{MailPalette.Text};white-space:nowrap;">{WebUtility.HtmlEncode(row.Value)}</td>
            </tr>
            """;
    }

    /// <summary>The sentences closing a part, in the paragraphs' own voice.</summary>
    private static string Notes(IReadOnlyList<string> notes) =>
        string.Concat(notes.Select(note =>
            $"""<p class="dw-text" style="margin:0 0 16px;font-family:{BodyFont};font-size:15px;line-height:23px;color:{MailPalette.Text};">{WebUtility.HtmlEncode(note)}</p>"""));

    /// <summary>
    /// Why the reader is receiving a scheduled message and how to stop it, in the footer.
    /// </summary>
    /// <remarks>
    /// In the footer, where every reader looks for it, and as a link of its own rather than hidden
    /// in a sentence: a message that is hard to stop is reported as spam instead, and that costs the
    /// delivery of every message the product sends, not only this one.
    /// </remarks>
    private static string StopLine(MailStop? stop) =>
        stop is null
            ? string.Empty
            : $"""<p class="dw-subtle" style="margin:8px 0 0;font-family:{BodyFont};font-size:12px;line-height:19px;color:{MailPalette.Subtle};">{WebUtility.HtmlEncode(stop.Reason)} <a href="{WebUtility.HtmlEncode(stop.Link)}" class="dw-link" style="color:{MailPalette.AccentText};text-decoration:underline;">{WebUtility.HtmlEncode(stop.Action)}</a></p>""";

    /// <summary>
    /// The one thing to do.
    /// </summary>
    /// <remarks>
    /// Twice: once as a shape Outlook's renderer understands, which ignores padding on a link and
    /// would otherwise draw the label with no button around it at all, and once as an ordinary link
    /// for every other client. Each is hidden from the other.
    /// </remarks>
    private static string Button(string action, string encodedLink)
    {
        var label = WebUtility.HtmlEncode(action);

        // Outlook's shape needs a width in pixels and cannot measure its own label, so one is
        // estimated from the label's length rather than fixed — a number that is right for today's
        // longest label is the kind that is wrong for the next one and nobody notices.
        var width = Math.Clamp((action.Length * 9) + 56, 190, 380);

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" style="margin:8px 0 26px;">
            <tr><td>
            <!--[if mso]>
            <v:roundrect xmlns:v="urn:schemas-microsoft-com:vml" xmlns:w="urn:schemas-microsoft-com:office:word" href="{encodedLink}" style="height:46px;v-text-anchor:middle;width:{width}px;" arcsize="22%" stroke="f" fillcolor="{MailPalette.Accent}">
            <w:anchorlock/>
            <center style="color:{MailPalette.OnAccent};font-family:{BodyFont};font-size:16px;font-weight:600;">{label}</center>
            </v:roundrect>
            <![endif]-->
            <!--[if !mso]><!-->
            <a href="{encodedLink}" class="dw-button" style="display:inline-block;padding:14px 28px;border-radius:10px;background:{MailPalette.Accent};color:{MailPalette.OnAccent};font-family:{BodyFont};font-size:16px;line-height:18px;font-weight:600;text-decoration:none;">{label}</a>
            <!--<![endif]-->
            </td></tr>
            </table>
            """;
    }

    /// <summary>The small print, below a hairline so the message above it can stay short.</summary>
    private static string Footnotes(IReadOnlyList<string> footnotes)
    {
        if (footnotes.Count == 0)
        {
            return string.Empty;
        }

        var lines = string.Concat(footnotes.Select((footnote, index) =>
        {
            // The gap belongs between two of these, not under the last one, where it would add to
            // the card's own padding and leave a hole below the final sentence.
            var gap = index == footnotes.Count - 1 ? "0" : "0 0 12px";

            return $"""<p class="dw-muted" style="margin:{gap};font-family:{BodyFont};font-size:14px;line-height:22px;color:{MailPalette.Muted};">{WebUtility.HtmlEncode(footnote)}</p>""";
        }));

        return $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="margin:26px 0 0;">
            <tr><td class="dw-rule" style="border-top:1px solid {MailPalette.Border};padding:22px 0 0;">{lines}</td></tr>
            </table>
            """;
    }

    /// <summary>
    /// Where the message leads, as a reader would name it.
    /// </summary>
    /// <remarks>
    /// Taken from the link rather than from configuration, so that the installation named in the
    /// footer is provably the one the button goes to. A footer naming somewhere other than where
    /// the button leads is the shape of every phishing message ever written.
    /// </remarks>
    private static string Host(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var address) ? address.Host : ProductName;
}

/// <summary>
/// Somebody a message is being sent to.
/// </summary>
/// <param name="Address">Their mailbox.</param>
/// <param name="Name">What to call them, where anything is known.</param>
public readonly record struct Recipient(string Address, string? Name)
{
    /// <summary>
    /// What to greet them by.
    /// </summary>
    /// <remarks>
    /// Their address where no name was given. An account created by somebody who left the name
    /// blank is greeted by the thing they did give rather than by a blank space or by "there".
    /// </remarks>
    public string Greeting => string.IsNullOrWhiteSpace(Name) ? Address : Name.Trim();
}
