using System.Collections.Immutable;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Classification;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Picks out the visitors the engine concluded were crawlers, for a list of where a period's
/// visitors came from.
/// </summary>
/// <remarks>
/// <para>
/// A crawler arrives naming nowhere: it fetches the address it was given and no page linked it
/// there. Left to its arrival, every crawler would be counted with the people who typed an address
/// in or opened a bookmark, and on most websites crawlers outnumber them. Where somebody asks about
/// everybody, a crawler is therefore counted as what the engine concluded it was rather than by the
/// address it named, and an address it did name is set aside with the rest of its arrival — what a
/// crawler says sent it is not a link anybody followed.
/// </para>
/// <para>
/// "Crawler" is the four verdicts that say so by name: a search engine's, a confirmed AI one, one
/// that only says it is an AI one, and a crawler nobody could name. Other machinery is not swept in:
/// an uptime check or an automated browser is not a crawler, and naming it one would be a claim the
/// verdict does not make.
/// </para>
/// <para>
/// A visitor key can stand for more than one visit, and a visitor is a crawler when every visit of
/// theirs the engine has judged within the window was a crawler's. One judged anything else is
/// counted by their arrival as before, since a single key that was a person once is not a crawler's
/// key; a visit not yet judged decides nothing either way. Each visit is reduced to its newest
/// verdict first, by the reduction the breakdown of who came uses, and verdicts are read from a day
/// before the window — as long as a visit can be — so a visit running into the window from the
/// evening before is judged with it.
/// </para>
/// <para>
/// Asked about people alone, nothing is picked out: no visit the engine concluded was a person is a
/// crawler's, so the list kept to people is written exactly as it would be with no crawlers at all.
/// </para>
/// <para>
/// What the row of crawlers is made of is read from the same selection, carrying each crawler's
/// verdict, the name it went by and the company that confirmed it — see <see cref="Named"/>.
/// </para>
/// </remarks>
internal static class JudgedCrawlers
{
    /// <summary>Placeholder the verdicts that name a crawler bind to.</summary>
    public const string CategoriesParameter = "crawler_categories";

    /// <summary>Placeholder the reason a confirmed crawler carries binds to.</summary>
    public const string ConfirmedCodeParameter = "confirmed_code";

    /// <summary>Placeholder the reason a crawler that gave a catalogued name carries binds to.</summary>
    public const string DeclaredCodeParameter = "declared_code";

    /// <summary>Where the next expression of a statement's list begins, after the one before it.</summary>
    private const string Onto = ",\n    ";

    /// <summary>Whether the visitor a row stands for is one of those picked out.</summary>
    private const string PickedOut = "visitor_key IN (SELECT visitor_key FROM crawled)";

    /// <summary>The verdicts that name a crawler.</summary>
    private static readonly ImmutableArray<TrafficCategory> Categories =
    [
        TrafficCategory.KnownSearchCrawler,
        TrafficCategory.KnownAiCrawler,
        TrafficCategory.SuspectedAiCrawler,
        TrafficCategory.GenericWebCrawler,
    ];

    /// <summary>The visitors whose every judged visit in the window was a crawler's.</summary>
    private const string Crawled = """
        crawled AS
            (
                SELECT visitor_key
                FROM
                (
                    SELECT
                        splitByChar(':', session_key)[1] AS visitor_key,
                        argMax(category, (ruleset_major, ruleset_minor, classified_at)) AS category,
                        argMax(ended_at, (ruleset_major, ruleset_minor, classified_at)) AS ended
                    FROM session_classifications
                    WHERE site_id = {site_id:UUID}
                      AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64} - {longest_visit_seconds:Int64} * 1000, 'UTC')
                      AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                    GROUP BY session_key
                )
                WHERE ended >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                GROUP BY visitor_key
                HAVING countIf(toString(category) NOT IN {crawler_categories:Array(String)}) = 0
            )
        """;

    /// <summary>
    /// The same visitors, each with the verdict, the crawler name and the company of their newest
    /// judged visit.
    /// </summary>
    /// <remarks>
    /// The name is the catalogue's own spelling carried by the verdict, never text the visitor wrote,
    /// and the company is read from a confirmation alone — so a visit nothing confirmed carries the
    /// name it gave and no company, however plainly the name belongs to one. A visitor's visits can
    /// in principle differ, and the newest is the one a reader would see first on any list of them.
    /// </remarks>
    private const string CrawledNamed = """
        crawled AS
            (
                SELECT
                    visitor_key,
                    argMax(verdict, ended) AS category,
                    argMax(named, ended) AS crawler_name,
                    argMax(vouched, ended) AS crawler_operator
                FROM
                (
                    SELECT
                        splitByChar(':', session_key)[1] AS visitor_key,
                        argMax(category, (ruleset_major, ruleset_minor, classified_at)) AS verdict,
                        argMax(ended_at, (ruleset_major, ruleset_minor, classified_at)) AS ended,
                        argMax(
                            signal_parameters[indexOf(signal_codes, {declared_code:String})]['token'],
                            (ruleset_major, ruleset_minor, classified_at)) AS named,
                        argMax(
                            signal_parameters[indexOf(signal_codes, {confirmed_code:String})]['operator'],
                            (ruleset_major, ruleset_minor, classified_at)) AS vouched
                    FROM session_classifications
                    WHERE site_id = {site_id:UUID}
                      AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64} - {longest_visit_seconds:Int64} * 1000, 'UTC')
                      AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                    GROUP BY session_key
                )
                WHERE ended >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                GROUP BY visitor_key
                HAVING countIf(toString(verdict) NOT IN {crawler_categories:Array(String)}) = 0
            )
        """;

    /// <summary>
    /// How a list of sources is written for a population: what follows the selections it reads,
    /// whether a visitor is a crawler, and the values that test binds.
    /// </summary>
    /// <param name="Following">
    /// The expression that follows the selections a statement reads, beginning with the separator
    /// that joins it on. Nothing about people.
    /// </param>
    /// <param name="Test">
    /// Whether the visitor a row of one visitor stands for is a crawler, as <c>1</c> or <c>0</c>. Expects
    /// the selection it is written in to be grouped by <c>visitor_key</c>.
    /// </param>
    /// <param name="Parameters">The values the expression binds. Nothing about people.</param>
    public readonly record struct Picked(string Following, string Test, ImmutableArray<QueryParameter> Parameters);

    /// <summary>
    /// Decides how a list of sources picks out crawlers for whoever it is asked about.
    /// </summary>
    /// <param name="population">Who the statement is asked about.</param>
    /// <returns>What to write, and what to bind.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The population is not one the vocabulary defines.</exception>
    public static Picked Among(Population population) => population switch
    {
        Population.Everybody => new($"{Onto}{Crawled}", PickedOut, CrawlerParameters()),
        Population.People => new(string.Empty, "0", []),
        _ => throw new ArgumentOutOfRangeException(nameof(population), population, "Ask about everybody or about people."),
    };

    /// <summary>
    /// Picks out the crawlers among everybody as <see cref="Among"/> does, with the selection
    /// carrying <c>category</c>, <c>crawler_name</c> and <c>crawler_operator</c> for each of them.
    /// </summary>
    /// <returns>What to write, and what to bind.</returns>
    public static Picked Named() => new(
        $"{Onto}{CrawledNamed}",
        PickedOut,
        [
            .. CrawlerParameters(),
            new QueryParameter(DeclaredCodeParameter, SignalCodes.DeclaredCrawler),
            new QueryParameter(ConfirmedCodeParameter, SignalCodes.ConfirmedCrawler),
        ]);

    /// <summary>What every selection of crawlers binds: how far back a visit can begin, and the verdicts.</summary>
    private static ImmutableArray<QueryParameter> CrawlerParameters() =>
    [
        StatementBindings.LongestVisit(),
        new QueryParameter(
            CategoriesParameter,
            Categories.Select(category => StoredNames.CategoryNames[category]).ToArray()),
    ];
}
