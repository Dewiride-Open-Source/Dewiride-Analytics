using System.Globalization;

namespace Dewiride.Analytics.Classification;

/// <summary>
/// Identifies the exact set of detection rules that produced a verdict.
/// </summary>
/// <remarks>
/// Stamped on every stored classification and on every aggregate row derived from one. This
/// is what lets the store say which ruleset produced a number, lets a window be
/// deterministically re-classified when the rules improve, and lets a rebuild be told apart
/// from a regression. Without it, improving the rules would silently rewrite history with no
/// way to explain the change to a customer who noticed.
/// </remarks>
/// <param name="Major">Incremented when a change can move sessions between categories.</param>
/// <param name="Minor">Incremented when weights or thresholds change within the same categories.</param>
public readonly record struct RulesetVersion(int Major, int Minor) : IComparable<RulesetVersion>
{
    /// <summary>The ruleset currently compiled into this build.</summary>
    /// <remarks>
    /// <para>
    /// Thirteen point one, because Google's name stood for every address Google answers on, and a
    /// class following its teacher's link from Google Classroom arrived as visitors from a search
    /// engine. Only Google's search pages — <c>google.</c> or <c>www.google.</c> in front of a
    /// country's suffix — are a search now. Google Classroom is a link, and so is every other Google
    /// address the catalogue does not name, which stands for itself. Google's Android application,
    /// which a browser opened from it names by its package, is the search engine it is.
    /// </para>
    /// <para>
    /// What changes is the kind of site a visit is said to have been sent by, which the engine
    /// carries only in the reason it gives. Whether another site sent the visit at all is unchanged,
    /// and that is all any rule weighs, so no category, band, weight or threshold moves and this is a
    /// minor version. History is judged again all the same, so the reasons on record name the kind
    /// the screens do.
    /// </para>
    /// <para>
    /// Thirteen, because machines of three kinds were being called people, and a page nobody looked
    /// at was being called seen. Each was measured on real traffic.
    /// </para>
    /// <para>
    /// A network a company keeps for its own computers is weighed as a rented one is, and is never
    /// decided instead by what the visit then did. Browsers on Meta's own network opened each newly
    /// published post of one blog seconds after the blog shared it to Facebook, two to five at once,
    /// with Facebook named as the page that sent them; a visit another site sent, with the tracker
    /// having run and the first screen holding a quarter of the page, was a person at nought seconds.
    /// A visitor naming one of the company's own crawlers is left to what it called itself.
    /// </para>
    /// <para>
    /// Three more networks on which two companies rent out computers join the catalogue. A visit that
    /// came straight in over one and stayed fifteen seconds was a person.
    /// </para>
    /// <para>
    /// The engine is told for the first time what a browser said of its clock, which browser it named
    /// and which system it ran on. A visit that came straight in, with pointer and keys watched and
    /// nothing pressed, from a browser describing itself exactly as one of two fleets measured on real
    /// traffic did — Chrome on Linux, asking for American English, with its clock eight hours ahead of
    /// UTC, or with its clock on UTC and a window exactly 1,280 by 800 — points toward automation above
    /// the weight fifteen seconds carry. Every part of that is the browser's own account of itself,
    /// and it is read as that.
    /// </para>
    /// <para>
    /// How far down a page came into view counts only where some page of the visit was on screen at
    /// all, so a page another site sent and nobody ever looked at is no longer a page seen a quarter of
    /// the way down.
    /// </para>
    /// <para>
    /// Categories move, so this is a major version: what twelve called a person, or could not tell
    /// about, on a company's own network, in either fleet's description, or coming straight in over a
    /// newly catalogued rented network, thirteen calls automation; a visit another site sent over such
    /// a network is weighed as over any rented one, a person where it was used and otherwise one
    /// thirteen could not tell about; and what twelve called a person because a page nobody looked at
    /// counted as seen, thirteen calls a visit it could not tell about. Verdicts are kept per ruleset,
    /// so every earlier answer stays on record and history is re-judged rather than rewritten.
    /// </para>
    /// <para>
    /// Twelve, because a visit that came straight in has only its time to speak for it. A fleet of
    /// browsers measured on real traffic opened one page in a window three thousand pixels tall and
    /// closed it, half of them within half a second, and the first screen alone counted as a quarter
    /// of the page seen, which with the tracker having run was enough to call most of them a person.
    /// Where nothing named a sender, a visit is now a person only where its pages stayed fifteen
    /// seconds, said as they were left: under that, the time and how far down a page was seen are too
    /// light to count. A press of the pointer or a key points nowhere however long the pages stayed,
    /// because a program can press as easily as anybody. Over a rented network such a visit is weighed
    /// as any other, whatever was pressed.
    /// </para>
    /// <para>
    /// The engine is told for the first time how tall a window was. Where nothing named a sender, a
    /// window over 2,560 pixels tall and more than 2.2 times as tall as it is wide, on anything not
    /// saying it is a phone, points toward automation, and short of fifteen seconds it settles the
    /// answer. Fifteen seconds outweigh it, with the window shown against the conclusion.
    /// </para>
    /// <para>
    /// A visit another site sent is judged exactly as it was under eleven, in category and in band.
    /// </para>
    /// <para>
    /// Categories move, so this is a major version: what eleven called a person on a short stay, a page
    /// merely shown or a press, twelve calls a visit it could not tell about, or automation where a
    /// window taller than a screen or something else pointed that way and only those outweighed it; and
    /// what eleven could not tell about in such a window, twelve calls automation. Verdicts are kept per
    /// ruleset, so every earlier answer stays on record and history is re-judged rather than rewritten.
    /// </para>
    /// <para>
    /// Eleven, because a page left open is not a page read, and a wait cut short is a program's.
    /// Fleets of browsers measured on real traffic opened one page, waited and were switched off
    /// without closing it, and the time the tracker reported while the page stayed open was counted
    /// as somebody reading — enough, with the tracker having run, to call each of them a person.
    /// Time now counts as reading only up to the last moment a page said it was being left; what it
    /// reported beyond that, where nothing else can explain the silence, is shown as pages left
    /// open, pointing the other way and too light to count. And a page whose first report of how it
    /// was going came sooner, by both of the clocks it carries, than the wait it was sent after is
    /// automation whatever else it did.
    /// </para>
    /// <para>
    /// Categories move, so this is a major version: what ten called a person on a page left open
    /// eleven calls a visit it could not tell about — or automation, where something else pointed
    /// that way and only the reading outweighed it — and what ten called a person or could not tell
    /// about on a wait cut short eleven calls automation. Verdicts are kept per ruleset, so every
    /// earlier answer stays on record and history is re-judged rather than rewritten.
    /// </para>
    /// <para>
    /// Ten, because a rented computer is not, on its own, a program. A visit over a network whose
    /// business is renting computers was automation whatever it did, because the network outweighed
    /// anything a reader does. The visits measured on Microsoft's network that a search sent read,
    /// saw a quarter of a page, pressed and typed as people on household connections do — which is
    /// what a desktop a company rents in a cloud, or staff sent out through a provider's security
    /// edge, would look like. Where the network is the only thing pointing toward automation, a
    /// visit on which a key was pressed, or one another site sent on which the pointer was then
    /// pressed or its pages read, is now a person with the network shown against it; one another
    /// site sent where neither happened is something the product could not tell; and one that came
    /// straight in with no key pressed is weighed exactly as before.
    /// </para>
    /// <para>
    /// Read means the visit's pages in front of somebody long enough in all for the reading to count
    /// by itself, with at least a quarter of one of them seen. How far down a page came into view
    /// counts the first screen, so a page short enough reaches a quarter by being shown, and on
    /// these networks that alone is not taken for somebody reading.
    /// </para>
    /// <para>
    /// The engine is told for the first time what kind of site sent a visit, and only that: an
    /// arrival from a search, an assistant, a social network or a link is a faint sign of somebody
    /// reading, too light to count. On an ordinary network it moves no verdict about a visit anything
    /// else was observed about; a visit it is the only observation of is something the product could
    /// not tell rather than too little to go on, which nothing this build collects produces. Ten is
    /// also walked with the answers kept for crawlers confirmed by the name their address answers
    /// to, so a visit an earlier ruleset confirmed that way stays confirmed after its address has
    /// been erased.
    /// </para>
    /// <para>
    /// Categories move, so this is a major version. Verdicts are kept per ruleset, so every earlier
    /// answer stays on record and history is re-judged rather than rewritten.
    /// </para>
    /// <para>
    /// Nine, because a person is never concluded from one thing. A browser running the tracker is
    /// the commonest thing an automated browser does too, so on its own it decides nothing: a
    /// visit is called a person only where two observations point that way and each is worth
    /// counting, or where one of them is substantial by itself — somebody scrolled, or read for a
    /// while, or used a pointer. One page opened and left, with the tracker having run and nothing
    /// else observed, is answered as something the product could not tell rather than as a person
    /// on slight signs, and a person is therefore never reported on slight signs at all.
    /// </para>
    /// <para>
    /// Three things moved besides. Three observations agreeing reach the firmest behavioural band
    /// whatever the heaviest of them weighs, so a reader who read, scrolled and clicked is stated
    /// firmly rather than held to a band no combination of a person's own behaviour could leave. A
    /// request for an administration page counts as probing only where the site refused it, so a
    /// site's own owner signing in is not a sweep for a way in. And a visitor that describes itself
    /// as a crawler in a name this product has no entry for is a crawler, and is said to be one
    /// without the name it gave being repeated.
    /// </para>
    /// <para>
    /// Categories move, so this is a major version: what eight called a person on one observation
    /// nine leaves open, what eight called a scanner for asking after its own login page nine calls
    /// whatever else it was, and what eight weighed as anonymous automation nine names as the
    /// crawler it said it was. Verdicts are kept per ruleset, so every earlier answer stays on
    /// record and history is re-judged rather than rewritten. No migration removes anything: every
    /// visit keeps its name, so the new verdict supersedes the old one under the same key. Both
    /// catalogues grew under this number too — sixteen crawler names, each from its operator's own
    /// page, and six data-centre networks that thirty days of real traffic showed sending visits
    /// nothing could name — so those visits move at the same time. A crawler name, a network or an
    /// exception added after this ships moves visits between categories as well, and is the next
    /// major rather than a footnote to this one.
    /// </para>
    /// <para>
    /// Eight, because a visit is now judged on everything stored about it rather than on the part
    /// that fell inside the stretch of time being worked through. A backlog is walked in stretches
    /// of a few hours, and a visit lying across the end of one of them was judged on what fitted
    /// and never looked at again — so what a verdict rested on depended on where a boundary
    /// happened to fall, which is the one thing a stored ruleset is supposed to rule out. Whether a
    /// visit is over is now asked of the moment nothing more can arrive, and activity is read a full
    /// day either side, which is as long as a visit can be.
    /// </para>
    /// <para>
    /// No category, band, weight or threshold moved. What changed is how much of a visit the engine
    /// is shown. Re-judging is where this is repaired: a departure sent hours after the page it
    /// names has long since arrived by the time history is walked again, so a visit judged in the
    /// moment on half its reading is judged on all of it now. What cannot be repaired is the last
    /// stretch before the present, where a report that has not arrived yet is a report nothing can
    /// account for.
    /// </para>
    /// <para>
    /// Seven, because a visit begins where somebody arrived. A tracker reports how a page is
    /// going, and reports it being left, from the page itself, and either report can reach the
    /// collector under a visitor key that never announced anything — a key is derived from the
    /// network a report came over and the day it arrived, so it changes under a reader who moves
    /// between networks and again at midnight. Six treated such a report as a visit in its own
    /// right, which counted one reader twice and put the second of them down as a person who
    /// arrived, read for a quarter of an hour and left.
    /// </para>
    /// <para>
    /// A report now belongs to the visit its own page was arrived at in, and one naming a page its
    /// visitor was never seen arriving at is left out. The page was delivered to somebody, but
    /// nothing on the report says which visit it belonged to, and inventing one is the kind of
    /// certainty this product does not claim.
    /// </para>
    /// <para>
    /// No category, band, weight or threshold moved. Visits that were always visits are judged on
    /// exactly the evidence they were judged on before, except where a departure reported after a
    /// long pause is read in the same pass as the visit it names, in which case the reading it
    /// carries goes back to that visit. What changed is which activity is a visit at all.
    /// </para>
    /// <para>
    /// Verdicts are kept per ruleset, so every earlier answer stays on record and history is
    /// re-judged rather than rewritten. What six recorded as a visit and seven does not is removed
    /// by <c>0008_visits_that_never_began</c>, because no later ruleset can supersede a verdict on
    /// something that will never be reconstructed again.
    /// </para>
    /// </remarks>
    public static RulesetVersion Current => new(13, 1);

    /// <summary>Compares two ruleset versions by major then minor component.</summary>
    /// <param name="other">The version to compare against.</param>
    /// <returns>A signed value indicating relative order.</returns>
    public int CompareTo(RulesetVersion other)
    {
        var major = Major.CompareTo(other.Major);
        return major != 0 ? major : Minor.CompareTo(other.Minor);
    }

    /// <summary>Determines whether one version precedes another.</summary>
    public static bool operator <(RulesetVersion left, RulesetVersion right) => left.CompareTo(right) < 0;

    /// <summary>Determines whether one version precedes or equals another.</summary>
    public static bool operator <=(RulesetVersion left, RulesetVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Determines whether one version follows another.</summary>
    public static bool operator >(RulesetVersion left, RulesetVersion right) => left.CompareTo(right) > 0;

    /// <summary>Determines whether one version follows or equals another.</summary>
    public static bool operator >=(RulesetVersion left, RulesetVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Renders the version as <c>major.minor</c>.</summary>
    /// <returns>The canonical string form.</returns>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}");

    /// <summary>Parses the canonical <c>major.minor</c> form.</summary>
    /// <param name="value">The string to parse.</param>
    /// <returns>The parsed version.</returns>
    /// <exception cref="FormatException">The value is not in <c>major.minor</c> form.</exception>
    public static RulesetVersion Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var separator = value.IndexOf('.', StringComparison.Ordinal);
        if (separator > 0
            && int.TryParse(value.AsSpan(0, separator), CultureInfo.InvariantCulture, out var major)
            && int.TryParse(value.AsSpan(separator + 1), CultureInfo.InvariantCulture, out var minor))
        {
            return new RulesetVersion(major, minor);
        }

        throw new FormatException($"'{value}' is not a valid ruleset version. Expected 'major.minor'.");
    }
}
