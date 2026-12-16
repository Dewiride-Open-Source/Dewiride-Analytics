using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Reduces the address a visitor arrived from to the site that sent them, and names it.
/// </summary>
/// <remarks>
/// <para>
/// A search engine answers on hundreds of addresses — <c>google.com</c>, <c>www.google.com</c> and
/// <c>google.co.in</c> are one place — so a list keyed on the hostname reports the busiest source
/// of a site's traffic at a fraction of its size on each of a dozen rows. A leading <c>www.</c> is
/// cut and the rest is reduced to the label in front of the public suffix, which is then looked up
/// in a catalogue that gives it a name and a kind.
/// </para>
/// <para>
/// That reduction is what makes the lookup safe. A referrer is written by whoever visited the
/// site, so matching a catalogue entry against any label in the address would let somebody who
/// registers <c>google.attacker.test</c> file their traffic under Google's name on a stranger's
/// dashboard. Taking the label in front of the suffix gives <c>attacker</c>, and the entry does
/// not match.
/// </para>
/// <para>
/// A name the catalogue marks as standing for its bare address alone matches only where it is the
/// first label left once <c>www.</c> is cut — <c>google.co.in</c>, never
/// <c>classroom.google.com</c>. Any other address under such a name is looked up whole, so the
/// catalogue can still name it, and is otherwise a site of its own: named by its address and
/// counted as a link.
/// </para>
/// <para>
/// Written once here because several statements need it: the one that ranks where a window's
/// visitors came from, the one that opens a single visit, the one that rebuilds what each visit
/// was so a reader can narrow to the sites that sent them, the one that lists visits with what
/// each was, the reading of who is here now, and the reconstruction the engine judges visits
/// from. A site is therefore named identically wherever it is shown, a visit is sent by the same
/// kind of site in the evidence it is judged on as on the screen it is listed on, and a correction
/// to the catalogue reaches all of them — the verdicts included, which keep the kind they were
/// judged with until history is judged again, so such a correction ships with new rules.
/// </para>
/// <para>
/// Every value it depends on is bound by the caller from <see cref="Parameters"/> — the site's
/// own address, the approximate public-suffix list, the three parallel catalogue arrays, and the
/// names that stand for their bare address alone. Nothing here is concatenated from anything a
/// caller supplied.
/// </para>
/// </remarks>
internal static class SendingSites
{
    private const string SiteDomainParameter = "site_domain";
    private const string SuffixesParameter = "second_levels";
    private const string SourceKeysParameter = "source_keys";
    private const string SourceNamesParameter = "source_names";
    private const string SourceChannelsParameter = "source_channels";
    private const string BareAddressKeysParameter = "bare_address_keys";

    /// <summary>Where a carried-through column sits in the statement this writes.</summary>
    private const string ColumnIndent = "\n            ";

    /// <summary>Where a further condition on the activity read sits.</summary>
    private const string ConditionIndent = "\n          AND ";

    /// <summary>
    /// The catalogue of sending sites, held as the arrays the store binds.
    /// </summary>
    /// <remarks>
    /// Copied once rather than converted per question, and as plain arrays because that is what
    /// the driver knows how to send as an <c>Array(String)</c>. They are bound rather than written
    /// into the statement so that what a reviewer reads in an approved statement stays the shape
    /// of the question instead of a hundred hostnames.
    /// </remarks>
    private static readonly string[] SecondLevels = [.. TrafficSources.SecondLevelSuffixes];

    private static readonly string[] SourceKeys = [.. TrafficSources.Keys];

    private static readonly string[] SourceNames = [.. TrafficSources.Names];

    private static readonly string[] SourceChannels = [.. TrafficSources.Channels];

    private static readonly string[] BareAddressKeys = [.. TrafficSources.BareAddressKeys];

    /// <summary>
    /// The activity a period itself holds.
    /// </summary>
    /// <remarks>
    /// What a statement that counts reports asks for: everything received inside the period and
    /// nothing else. A report either falls inside it or it does not, and no report outside it
    /// changes what one inside it says.
    /// </remarks>
    public static string ThePeriod { get; } = string.Join(
        ConditionIndent,
        "server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')",
        "server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')");

    /// <summary>
    /// The activity a period holds, and enough on either side of it to see whole the visits that
    /// cross its edges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a statement that counts visits asks for instead. A day either side, which is as long as
    /// a visit can be — see <see cref="VisitorKeys.LongestVisit"/> — so a visit touching the period
    /// at all is read whole.
    /// </para>
    /// <para>
    /// Reaching back matters most where a visit's identity is derived from when it began: read from
    /// the period's own start, a visit already under way has its arrival out of range, every report
    /// about it takes no part, and the visit vanishes from anything narrowed this way while still
    /// appearing in the list it was narrowed from. Reaching forward is what makes "this visit is
    /// over" an observation rather than an artefact of where the reading stopped.
    /// </para>
    /// <para>
    /// The idle timeout is no reach for this, close to hand as it is. A report about a page belongs
    /// to the visit that page was arrived at in however long the silence before it, so a visit is a
    /// chain that can have hours between its links and a timeout spans none of it.
    /// </para>
    /// </remarks>
    public static string ThePeriodAndTheVisitsAcrossIt { get; } = string.Join(
        ConditionIndent,
        "server_ts >= fromUnixTimestamp64Milli({from_ms:Int64} - {longest_visit_seconds:Int64} * 1000, 'UTC')",
        "server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + {longest_visit_seconds:Int64} * 1000, 'UTC')");

    /// <summary>
    /// The activity behind the visits on one page of a list, and enough on either side of them to
    /// see them whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a statement that describes the visits it is about to show asks for, rather than every
    /// visit the period holds. The page is a slice of verdicts already taken, so its span is known
    /// before any activity is read: from the earliest of those visits began to the latest of them
    /// ended, and a day either side on the same terms as
    /// <see cref="ThePeriodAndTheVisitsAcrossIt"/>. A page of twenty-five visits on a busy site
    /// costs about two days of that site's activity however long the period is.
    /// </para>
    /// <para>
    /// Expects a preceding <c>span</c> selection carrying <c>earliest_ms</c> and <c>latest_ms</c>,
    /// written by the compiler beside the page it describes and never by a caller. The store
    /// settles each scalar once and reads the activity as a range of its primary key, on the same
    /// terms as the bound a verdict puts on a single visit in <see cref="ThePeriodUpToTheVerdict"/>.
    /// A page holding no visits has no earliest or latest to settle, so both fall at the origin of
    /// the store's clock, where nothing was ever recorded, and the read returns nothing.
    /// </para>
    /// </remarks>
    public static string ThePageAndTheVisitsAcrossIt { get; } = string.Join(
        ConditionIndent,
        "server_ts >= fromUnixTimestamp64Milli((SELECT earliest_ms FROM span) - {longest_visit_seconds:Int64} * 1000, 'UTC')",
        "server_ts < fromUnixTimestamp64Milli((SELECT latest_ms FROM span) + {longest_visit_seconds:Int64} * 1000, 'UTC')");

    /// <summary>
    /// The activity one visit's verdict was reached from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a statement that shows a visit beside its verdict asks for. A verdict records the last
    /// instant of the activity it was reached from, and reading up to that instant is what makes
    /// the account of a visit and the reasons given for it two views of one thing rather than two
    /// answers.
    /// </para>
    /// <para>
    /// It matters because they can otherwise differ. The engine judges a visit once it has been
    /// quiet long enough to be over, and a page announcing that it is being left can reach the
    /// collector an hour after that — belonging to the visit all the same, and arriving too late
    /// for the verdict. Read without this bound, a reader is shown a trail of pages adding up to an
    /// hour of reading beside a sentence saying the visit was read for four minutes, and neither
    /// number is wrong.
    /// </para>
    /// <para>
    /// A visit nothing has judged yet is read to the end of the period, because there is no verdict
    /// for it to disagree with and the account is the only thing there is to show.
    /// </para>
    /// </remarks>
    public static string ThePeriodUpToTheVerdict { get; } = string.Join(
        ConditionIndent,
        "server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')",
        "server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')",
        TheVerdictReached);

    /// <summary>
    /// The last instant of the activity this visit's verdict was reached from, or the end of the
    /// period where nothing has judged it.
    /// </summary>
    /// <remarks>
    /// The visit is named the way the engine names one — the visitor and the instant it began,
    /// which are the two values the calling statement already binds to find it at all — so no
    /// third value travels and nothing a caller wrote reaches the comparison.
    /// </remarks>
    private const string TheVerdictReached = """
        server_ts <= (
                      SELECT if(
                          count() = 0,
                          fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'),
                          argMax(ended_at, (ruleset_major, ruleset_minor, classified_at)))
                      FROM session_classifications
                      WHERE site_id = {site_id:UUID}
                        AND session_key = concat(
                            {visitor_key:String}, ':', toString({from_ms:Int64})))
        """;

    /// <summary>
    /// Writes the reduction over a window of raw activity, ending in a <c>windowed</c> selection.
    /// </summary>
    /// <param name="window">
    /// Which activity takes part, as a condition over <c>events</c> beside the site. One of the
    /// four above, all written in this file: which one is a statement's choice, never a caller's.
    /// </param>
    /// <param name="carried">
    /// The columns of <c>events</c> the calling statement needs carried through. Each is a fixed
    /// identifier written by a compiler in this assembly and never by a caller.
    /// </param>
    /// <returns>
    /// Three expressions ending in <c>windowed</c>, which carries <paramref name="carried"/> plus
    /// <c>source_address</c>, <c>sending_host</c>, <c>source_site</c> and <c>source_channel</c>.
    /// </returns>
    public static string Of(string window, params string[] carried) =>
        Reduction(
            $"events\n        WHERE site_id = {{site_id:UUID}}{ConditionIndent}{window}",
            string.Join($",{ColumnIndent}", carried),
            "windowed");

    /// <summary>
    /// Writes the same reduction over a selection the calling statement has already read, ending in a
    /// selection of its own naming.
    /// </summary>
    /// <remarks>
    /// The reduction reads each report on its own, so it gives a report the same sending site whether
    /// it is applied to the reports as they arrive or to a selection that has settled whose they were
    /// first — which is how a statement reading kept rows beside reports worked out applies it to both
    /// at once.
    /// </remarks>
    /// <param name="selection">
    /// The selection to read, carrying <c>referrer</c>, <c>referrer_domain</c> and
    /// <paramref name="carried"/>. A fixed identifier written by a compiler in this assembly and never
    /// by a caller.
    /// </param>
    /// <param name="end">What the last of the three expressions is called. Fixed in the same way.</param>
    /// <param name="carried">
    /// The columns of the selection the calling statement needs carried through. Fixed in the same way.
    /// </param>
    /// <returns>
    /// Three expressions ending in <paramref name="end"/>, which carries <paramref name="carried"/> plus
    /// <c>source_address</c>, <c>sending_host</c>, <c>source_site</c> and <c>source_channel</c>.
    /// </returns>
    public static string After(string selection, string end, params string[] carried) =>
        Reduction(selection, string.Join($",{ColumnIndent}", carried), end);

    /// <summary>
    /// What the reduction needs bound: the measured site's own address, the catalogue as three
    /// parallel arrays, and the names in it that stand for their bare address alone.
    /// </summary>
    /// <remarks>
    /// The catalogue is applied when the question is asked rather than resolved into a stored
    /// column when the traffic arrives, so correcting an entry re-answers every period a screen
    /// asks about instead of leaving the same visit classified two ways depending on when it
    /// happened to arrive. The engine's reconstruction binds it too, and a verdict keeps the kind
    /// it was judged with until history is judged again, so such a correction ships with new rules
    /// rather than on its own. Binding it also keeps a hostile referrer on the value side of the
    /// boundary, which is the rule every compiler here is built on.
    /// </remarks>
    /// <param name="siteDomain">
    /// The measured site's own address, so it never appears as a source of its own traffic. Read
    /// from the site catalogue and never from a request, so a caller cannot decide whose traffic is
    /// left out of somebody else's answer.
    /// </param>
    /// <returns>The six values, in the order the statements bind them.</returns>
    public static QueryParameter[] Parameters(string siteDomain) =>
    [
        new(SiteDomainParameter, siteDomain),
        new(SuffixesParameter, SecondLevels),
        new(SourceKeysParameter, SourceKeys),
        new(SourceNamesParameter, SourceNames),
        new(SourceChannelsParameter, SourceChannels),
        new(BareAddressKeysParameter, BareAddressKeys),
    ];

    /// <summary>
    /// Reads the kind of a sending site back.
    /// </summary>
    /// <remarks>
    /// A visit nothing sent is held as an empty text and reads as direct, which is not "nobody
    /// sent them" but "nothing said who did". A spelling this build does not know reads the same
    /// way rather than throwing.
    /// </remarks>
    /// <param name="stored">What the statement handed back.</param>
    /// <returns>The kind of site.</returns>
    public static SourceChannel KindOf(string stored) =>
        TrafficSources.Kinds.TryGetValue(stored, out var kind) ? kind : SourceChannel.Direct;

    private static string Reduction(string source, string columns, string end) => $$"""
        arrived AS
            (
                SELECT
                    {{columns}},
                    referrer AS source_address,
                    if(
                        referrer_domain != ''
                        AND referrer_domain != {site_domain:String}
                        AND NOT endsWith(referrer_domain, concat('.', {site_domain:String})),
                        if(
                            startsWith(referrer_domain, 'www.'),
                            substring(referrer_domain, 5),
                            referrer_domain),
                        '') AS sending_host
                FROM {{source}}
            ),
            named AS
            (
                SELECT
                    *,
                    splitByChar('.', sending_host) AS labels,
                    multiIf(
                        length(labels) < 2, 1,
                        length(labels) > 2
                            AND has({second_levels:Array(String)}, arrayElement(labels, -2)),
                            length(labels) - 2,
                        length(labels) - 1) AS name_at,
                    arrayElement(labels, name_at) AS sending_name,
                    multiIf(
                        has({source_keys:Array(String)}, sending_host), sending_host,
                        name_at > 1 AND has({bare_address_keys:Array(String)}, sending_name), sending_host,
                        sending_name) AS catalogue_key
                FROM arrived
            ),
            {{end}} AS
            (
                SELECT
                    {{columns}},
                    source_address,
                    sending_host,
                    transform(
                        catalogue_key,
                        {source_keys:Array(String)},
                        {source_names:Array(String)},
                        sending_host) AS source_site,
                    if(
                        sending_host = '',
                        '',
                        transform(
                            catalogue_key,
                            {source_keys:Array(String)},
                            {source_channels:Array(String)},
                            'link')) AS source_channel
                FROM named
            )
        """;
}
