namespace Dewiride.Analytics.Infrastructure.Notifications;

/// <summary>
/// What one message says, before it is given a shape.
/// </summary>
/// <remarks>
/// <para>
/// Separated from the rendering so that the two forms every message is sent in — HTML and plain
/// text — are written from one description rather than composed twice. Composing them separately
/// is how the plain text quietly stops matching, and the plain text is what a reader whose client
/// refuses HTML actually sees.
/// </para>
/// <para>
/// Every message this product sends is about somebody's account and asks them to do exactly one
/// thing. That is why there is one action rather than a list: a message offering two things to do
/// gets neither done.
/// </para>
/// </remarks>
public sealed record MailContent
{
    /// <summary>
    /// The subject line, which is also the heading at the top of the message.
    /// </summary>
    /// <remarks>
    /// One line for both, so that what somebody read in their inbox is what greets them when they
    /// open it. A subject that promises something the message then words differently is how a
    /// reader starts wondering whether it is genuine.
    /// </remarks>
    public required string Subject { get; init; }

    /// <summary>
    /// The line an inbox shows beside the subject, before anybody opens anything.
    /// </summary>
    /// <remarks>
    /// Written rather than left to the client, which otherwise takes the first words of the body —
    /// "Hi Jagdish," for every message this product has ever sent. It is the second most-read line
    /// in any message and the one most often left to chance.
    /// </remarks>
    public required string Preheader { get; init; }

    /// <summary>What the message says, one paragraph per entry.</summary>
    public required IReadOnlyList<string> Paragraphs { get; init; }

    /// <summary>What the one thing to do is called.</summary>
    public required string Action { get; init; }

    /// <summary>Where that one thing happens.</summary>
    public required string Link { get; init; }

    /// <summary>
    /// Figures the message is about, where it is about figures.
    /// </summary>
    /// <remarks>
    /// A number belongs in a row with its name beside it rather than in the middle of a sentence,
    /// where a reader has to parse prose to find the one thing they opened the message for.
    /// </remarks>
    public IReadOnlyList<MailFact> Facts { get; init; } = [];

    /// <summary>
    /// Lines the reader is to copy exactly as they are, where the message carries any.
    /// </summary>
    /// <remarks>
    /// Set apart from the paragraphs in a monospaced face, one entry per line, because these are
    /// pasted somewhere rather than read: a line broken where a sentence would break, or wrapped by
    /// a client that took it for prose, is a line that no longer works once it has been pasted.
    /// </remarks>
    public IReadOnlyList<string> Code { get; init; } = [];

    /// <summary>
    /// The small print: how long a link lasts, and what to do if the message was not expected.
    /// </summary>
    /// <remarks>
    /// Kept apart from the paragraphs because it is read differently — skimmed, or read closely by
    /// somebody who is worried. Setting it below the action and in a quieter voice is what lets
    /// the paragraphs stay short.
    /// </remarks>
    public IReadOnlyList<string> Footnotes { get; init; } = [];

    /// <summary>
    /// Parts of the message that each report on one thing, set after the paragraphs and before the
    /// one thing to do.
    /// </summary>
    /// <remarks>
    /// For a message that reports on several things at once — a week on each of somebody's
    /// websites — where each needs a heading of its own, its figures, a picture and a list or two.
    /// A reader looking for the one they care about finds it by its heading rather than by reading
    /// down a single column of figures that belong to different things.
    /// </remarks>
    public IReadOnlyList<MailSection> Sections { get; init; } = [];

    /// <summary>
    /// How to stop receiving the message, where it is sent on a schedule rather than in answer to
    /// something the reader did.
    /// </summary>
    /// <remarks>
    /// Nothing for every other message: a reader cannot stop the answer to a request they made, and
    /// a link offering to would be a promise the product does not keep.
    /// </remarks>
    public MailStop? Stop { get; init; }
}

/// <summary>
/// One figure, and what it is.
/// </summary>
/// <param name="Label">What the figure is, in the words somebody would ask for it.</param>
/// <param name="Value">The figure, already written the way it should be read.</param>
public readonly record struct MailFact(string Label, string Value);

/// <summary>
/// One part of a message that reports on one thing.
/// </summary>
/// <remarks>
/// Every part is optional except the heading, and an empty one is left out rather than drawn as an
/// empty frame: a website with nothing to list has no list, not a list of nothing.
/// </remarks>
public sealed record MailSection
{
    /// <summary>What the part is about, such as a website's address.</summary>
    public required string Heading { get; init; }

    /// <summary>The line under the heading saying which stretch of time it covers, where it covers one.</summary>
    public string? Caption { get; init; }

    /// <summary>The headline figures, side by side.</summary>
    public IReadOnlyList<MailFigure> Figures { get; init; } = [];

    /// <summary>A picture of one figure across the stretch, a bar for each part of it.</summary>
    public MailBars? Bars { get; init; }

    /// <summary>Short lists, each busiest first.</summary>
    public IReadOnlyList<MailRanking> Rankings { get; init; } = [];

    /// <summary>Sentences about the part, after everything else in it.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>
/// A headline figure, and how it moved.
/// </summary>
/// <param name="Label">What the figure is.</param>
/// <param name="Value">The figure, already written the way it should be read.</param>
/// <param name="Change">
/// How it moved against the stretch before, in words — "Up 12%" — or nothing where it is not
/// compared. Words rather than a colour or an arrow alone, because a mail client may show neither.
/// </param>
public readonly record struct MailFigure(string Label, string Value, string? Change);

/// <summary>
/// A row of bars, one for each part of a stretch.
/// </summary>
/// <remarks>
/// Every bar carries its figure in writing above it, so nothing is said by a bar's height alone: a
/// reader whose client does not draw the bars, or who cannot see them, reads the same figures.
/// </remarks>
/// <param name="Caption">What the bars count.</param>
/// <param name="Bars">The bars, in order.</param>
public sealed record MailBars(string Caption, IReadOnlyList<MailBar> Bars);

/// <summary>
/// One bar.
/// </summary>
/// <param name="Label">The part of the stretch it stands for, such as a weekday.</param>
/// <param name="Value">Its figure.</param>
public readonly record struct MailBar(string Label, long Value);

/// <summary>
/// A short list, busiest first.
/// </summary>
/// <param name="Title">What the list is.</param>
/// <param name="Rows">The rows, each a name and its figure.</param>
public sealed record MailRanking(string Title, IReadOnlyList<MailFact> Rows);

/// <summary>
/// How to stop receiving a message that is sent on a schedule.
/// </summary>
/// <remarks>
/// Two addresses, because two different things act on them. A reader follows <see cref="Link"/> to
/// a page that asks them to confirm; a mail client that offers its own unsubscribe button posts to
/// <see cref="OneClick"/> directly, as RFC 8058 describes, and nothing else may ever change anything
/// by merely fetching an address — a link scanner opens every link in a message before anybody
/// reads it.
/// </remarks>
/// <param name="Reason">Why the reader is receiving it, such as how often it comes.</param>
/// <param name="Action">What following the link does.</param>
/// <param name="Link">The page a reader opens to stop it.</param>
/// <param name="OneClick">The address a mail client posts to when the reader uses its own button.</param>
public sealed record MailStop(string Reason, string Action, string Link, string OneClick);
