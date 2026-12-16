using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Classification.Identity;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Turns a question from the analytics vocabulary into a statement for the telemetry store.
/// </summary>
/// <remarks>
/// <para>
/// Every statement it produces comes from two sources and no others: text written here, and the
/// fixed tables below that map each closed enumeration onto an approved fragment. Nothing a caller
/// supplies is ever concatenated — values are bound, and the site identifier and time zone come
/// from an authorisation decision rather than from the request.
/// </para>
/// <para>
/// One of the four compilers in this project, and the only one reachable from a request. The
/// other three work on a site they were handed rather than on one a caller named: one rebuilds visits
/// for the detection engine, <see cref="ConsolidationSqlCompiler"/> counts a website's finished
/// months for keeping, and <see cref="KeepingSqlCompiler"/> keeps its settled days worked out. Between
/// them they write all the SQL this product sends, under the same rule.
/// </para>
/// <para>
/// That matters more here than in most applications. This product's own data is written by
/// whoever is crawling the customer's site, so user agents, referrers and requested paths are
/// hostile text by default. Keeping them permanently on the value side of the boundary is what
/// lets the rest of the system treat them as ordinary data.
/// </para>
/// <para>
/// A question that counts a stretch reads the website's settled days from the rows kept of them and
/// works out only the rest (<see cref="KeptReports"/>), split once, at a midnight bound as a value
/// (<see cref="KeptCoverage"/>): the statement is the same whatever was kept, and only where it splits
/// changes.
/// </para>
/// <para>
/// Fifteen of the questions that read activity may be asked of people alone. Each then has two
/// shapes chosen by what was asked, on the terms the visit list's two shapes were chosen: the
/// everybody shape reads no verdict and binds nothing for one, and the people shape is that
/// statement with the two expressions <see cref="JudgedPeople"/> writes placed after the settled
/// identity and its first aggregation reading from them. Three more, a website's kept months, the
/// views kept for its posts and the months kept of one post, are asked of people by reading the
/// figures kept for them beside everybody's — and the list of every page, one of the fifteen, reads
/// the months kept before its reports the same way.
/// </para>
/// </remarks>
public static class AnalyticsSqlCompiler
{
    private const string SiteIdsParameter = "site_ids";
    private const string FromParameter = StatementBindings.From;
    private const string ToParameter = StatementBindings.To;
    private const string TimeZoneParameter = StatementBindings.TimeZone;
    private const string LimitParameter = "limit";
    private const string OffsetParameter = "offset";
    private const string IdleParameter = "idle_seconds";
    private const string SettledParameter = "settled_ms";
    private const string VisitorKeyParameter = "visitor_key";
    private const string HostingNumbersParameter = "hosting_numbers";
    private const string HostingNamesParameter = "hosting_names";
    private const string CategoriesParameter = "categories";
    private const string StrengthsParameter = "strengths";
    private const string LeastPagesParameter = "least_pages";
    private const string DevicesParameter = "devices";
    private const string SourceKindsParameter = "source_kinds";
    private const string BrowsersParameter = "browsers";
    private const string SystemsParameter = "systems";
    private const string CountriesParameter = "countries";
    private const string TownsParameter = "towns";
    private const string NetworksParameter = "networks";
    private const string SourcesParameter = "sources";
    private const string EntryPagesParameter = "entry_pages";
    private const string MostValuesParameter = "most_values";
    private const string MaxRequestsParameter = "max_requests";
    private const string BeforeParameter = "before";
    private const string PostPathsParameter = "post_paths";
    private const string WordsParameter = "words";
    private const string WithinParameter = "within";
    private const string ConfirmedCodeParameter = "confirmed_code";
    private const string DeclaredCodeParameter = "declared_code";

    /// <summary>The two kinds of AI crawler a verdict can name: the confirmed, and the claimed.</summary>
    private static readonly ImmutableArray<TrafficCategory> AiCrawlerCategories =
        [TrafficCategory.KnownAiCrawler, TrafficCategory.SuspectedAiCrawler];

    /// <summary>
    /// What keeps a series to one post's paths: a line of its own directly after the selection the
    /// buckets are counted from, where both halves of the measurement have been reconciled across the
    /// whole window and, about people, the verdicts applied.
    /// </summary>
    /// <remarks>
    /// Kept to any earlier, the window would hold the post's reports alone, and a server's report of
    /// the post could no longer be told whose it was by the browser that echoed another page of the same
    /// visit — so the post would count a visitor twice that its row on the list of pages counts once.
    /// </remarks>
    private const string KeptToThePostsPaths = "\n        WHERE path IN {post_paths:Array(String)}";

    /// <summary>
    /// Aggregate per metric, over one visitor's activity on one page. Visitors counts the keys a page
    /// was delivered to in the bucket, so a reader still on a page opened in the bucket before is
    /// counted in that one and not again (ADR 0081). It excludes activity carrying no visitor key: a
    /// surface that could not derive one has not observed an anonymous visitor, it has observed
    /// nothing about who was there, and counting those together would invent a single busy phantom.
    /// </summary>
    private static readonly FrozenDictionary<TimeSeriesMetric, string> MetricExpressions =
        new Dictionary<TimeSeriesMetric, string>
        {
            [TimeSeriesMetric.PageViews] = "toInt64(sum(page_views))",
            [TimeSeriesMetric.Visitors] = ReconciledEvents.Visitors,
        }.ToFrozenDictionary();

    /// <summary>
    /// Which kept columns a question about a website's months reads, by who it is about.
    /// </summary>
    /// <remarks>
    /// A fixed table, on the terms <see cref="PlaceColumns"/> is: the population chooses between two
    /// lists written here, never a column a caller named.
    /// </remarks>
    private static readonly FrozenDictionary<Population, KeptColumn[]> KeptFigureColumns =
        new Dictionary<Population, KeptColumn[]>
        {
            [Population.Everybody] = KeptFiguresOf(string.Empty),
            [Population.People] = KeptFiguresOf("people_"),
        }.ToFrozenDictionary();

    /// <summary>
    /// Which kept column a question about a website's posts or pages reads the pages delivered from, by
    /// who it is about, on the terms of <see cref="KeptFigureColumns"/>.
    /// </summary>
    private static readonly FrozenDictionary<Population, string> KeptViewColumns =
        new Dictionary<Population, string>
        {
            [Population.Everybody] = "page_views",
            [Population.People] = "people_page_views",
        }.ToFrozenDictionary();

    /// <summary>
    /// Which resolved column a place list groups on.
    /// </summary>
    /// <remarks>
    /// A fixed table of identifiers and approved fragments, each written in this assembly, which
    /// is what keeps the grouping a choice between two statements rather than a caller-supplied
    /// column name.
    /// </remarks>
    private static readonly FrozenDictionary<LocationGrouping, string> PlaceColumns =
        new Dictionary<LocationGrouping, string>
        {
            [LocationGrouping.Country] = "country_code",
            [LocationGrouping.Town] = "city",
            [LocationGrouping.Network] = NamedNetworks.From(8),
        }.ToFrozenDictionary();

    /// <summary>The catalogue of hosting networks, held as the arrays the store binds.</summary>
    private static readonly uint[] HostingNumbers = [.. HostingNetworks.Numbers];

    /// <summary>What each of those networks is called on a screen.</summary>
    private static readonly string[] HostingNames = [.. HostingNetworks.Operators];

    /// <summary>
    /// What a place list carries alongside each row as the country it is in.
    /// </summary>
    /// <remarks>
    /// Nothing, on a list of networks. A network is not a place, and carrying a country would
    /// divide one company's datacentres into a row per country — which is the answer this grouping
    /// exists to escape, since a rented server reports the country it is racked in and a hundred
    /// of them read as an audience there.
    /// </remarks>
    private static readonly FrozenDictionary<LocationGrouping, string> PlaceCountryColumns =
        new Dictionary<LocationGrouping, string>
        {
            [LocationGrouping.Country] = "country_code",
            [LocationGrouping.Town] = "country_code",
            [LocationGrouping.Network] = "''",
        }.ToFrozenDictionary();

    /// <summary>
    /// The address one visitor's source sent them from.
    /// </summary>
    /// <remarks>
    /// The sending address as the reduction holds it, without a leading <c>www.</c>, with the path
    /// of the sending page after it and everything from the question mark onwards cut — that part
    /// is somebody else's site carrying somebody else's state, and which page sent the readers is
    /// answered without it. Where the browser named the site and no page, which most do, the
    /// address is the site alone rather than the site with a slash after it. Read only where a
    /// sending site was named, so a visitor moving between the measured site's own pages never
    /// contributes one.
    /// </remarks>
    private const string SendingAddress =
        "if(path(source_address) IN ('', '/'), sending_host, concat(sending_host, path(source_address)))";

    /// <summary>
    /// Keeps, of a window's settled visitors, those one source sent.
    /// </summary>
    /// <remarks>
    /// Placed after the selection it narrows, at the depth the source list nests it. The source is
    /// bound as a value: it reaches the engine from a request, and the name it is compared with was
    /// written by whoever visited the site.
    /// </remarks>
    private const string WithinOneSource = "\n    WHERE site = {within:String}";

    /// <summary>
    /// Which expression a source list groups on.
    /// </summary>
    /// <remarks>
    /// A fixed table of expressions written in this file, on the same terms as
    /// <see cref="PlaceColumns"/>. None reads anything a caller supplied.
    /// </remarks>
    private static readonly FrozenDictionary<SourceGrouping, string> SourceExpressions =
        new Dictionary<SourceGrouping, string>
        {
            [SourceGrouping.Site] = "source_site",
            [SourceGrouping.Address] = SendingAddress,
            [SourceGrouping.Kind] = "source_channel",
        }.ToFrozenDictionary();

    /// <summary>
    /// What a source list carries alongside each row as the site it belongs to.
    /// </summary>
    /// <remarks>
    /// Nothing, on a list of kinds. A kind is not a site, and a row carrying one would divide
    /// "search engines" into as many rows as there were search engines — which is the answer the
    /// list beside it already gives.
    /// </remarks>
    private static readonly FrozenDictionary<SourceGrouping, string> SourceSiteExpressions =
        new Dictionary<SourceGrouping, string>
        {
            [SourceGrouping.Site] = "source_site",
            [SourceGrouping.Address] = "source_site",
            [SourceGrouping.Kind] = "''",
        }.ToFrozenDictionary();

    /// <summary>
    /// Which resolved column a software list groups on.
    /// </summary>
    /// <remarks>
    /// A fixed table of identifiers written in this file, on the same terms as
    /// <see cref="PlaceColumns"/>.
    /// </remarks>
    private static readonly FrozenDictionary<SoftwareGrouping, string> SoftwareColumns =
        new Dictionary<SoftwareGrouping, string>
        {
            [SoftwareGrouping.Browser] = "browser_family",
            [SoftwareGrouping.OperatingSystem] = "operating_system",
        }.ToFrozenDictionary();

    /// <summary>
    /// Which measured figure a page-engagement list is ordered by.
    /// </summary>
    /// <remarks>
    /// A fixed table of identifiers written in this file, on the same terms as
    /// <see cref="PlaceColumns"/>. Both name a figure the statement below computes rather than a
    /// column of the store, so a ranking can never reach anything the statement did not choose to
    /// expose.
    /// </remarks>
    private static readonly FrozenDictionary<EngagementRanking, string> RankingExpressions =
        new Dictionary<EngagementRanking, string>
        {
            [EngagementRanking.Attention] = "median_engaged_ms",
            [EngagementRanking.Depth] = "median_depth",
        }.ToFrozenDictionary();

    /// <summary>
    /// Which end of a visit a page list counts.
    /// </summary>
    /// <remarks>
    /// A fixed table of identifiers written in this file, on the same terms as
    /// <see cref="PlaceColumns"/>. Both name a figure the statement below works out rather than a
    /// column of the store.
    /// </remarks>
    private static readonly FrozenDictionary<VisitPosition, string> PositionColumns =
        new Dictionary<VisitPosition, string>
        {
            [VisitPosition.Entry] = "entry_path",
            [VisitPosition.Exit] = "exit_path",
        }.ToFrozenDictionary();

    /// <summary>
    /// How one grouping reads a press: what names the row, what sort of control it was, and which
    /// presses take part at all.
    /// </summary>
    /// <param name="Name">Expression naming the row.</param>
    /// <param name="Control">Expression giving the kind of control, as text.</param>
    /// <param name="Presses">Predicate deciding which activity is counted.</param>
    private readonly record struct ActionShape(string Name, string Control, string Presses);

    /// <summary>
    /// The selection a window's presses are read into, which the count of presses reads from
    /// directly — with no identity to settle first — or through the verdicts on people.
    /// </summary>
    private const string Pressed = "pressed";

    /// <summary>
    /// What each way of gathering presses selects and counts.
    /// </summary>
    /// <remarks>
    /// Every fragment is a literal from this file, chosen by a member of a closed set. A caller
    /// picks the member; it never contributes a character of the statement.
    /// </remarks>
    private static readonly FrozenDictionary<ActionGrouping, ActionShape> ActionShapes =
        new Dictionary<ActionGrouping, ActionShape>
        {
            [ActionGrouping.Control] = new(
                "action_label",
                "toString(action_control)",
                "kind = 'Action'"),
            [ActionGrouping.Destination] = new(
                "action_target",
                "'Unknown'",
                "kind = 'Action' AND action_target_kind = 'External'"),
        }.ToFrozenDictionary();

    /// <summary>A window's reports with the place each came from.</summary>
    private static readonly string PlacesReceived = KeptReports.Reports(
        "kind",
        "surface",
        "path",
        "visitor_key",
        "country_code",
        "city",
        "network_owner",
        "autonomous_system",
        "server_ts");

    /// <summary>A window's reports with the kind of device each came from.</summary>
    private static readonly string DevicesReceived =
        KeptReports.Reports("kind", "surface", "path", "visitor_key", "device_class", "server_ts");

    /// <summary>A window's reports with what each measured of the reading it belongs to.</summary>
    private static readonly string ReadingsReceived = KeptReports.Reports(
        "surface",
        "path",
        "visitor_key",
        "server_ts",
        "engaged_ms",
        "scroll_depth_percent",
        "had_pointer_interaction",
        "had_keyboard_interaction");

    /// <summary>
    /// Everything about a window reduced to one row per reading.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A reading is one visitor on one page. A page reports its progress repeatedly while it is
    /// open and every report carries a running total rather than an instalment, so the largest
    /// report is what that reading came to — which is also what makes the two halves of the
    /// measurement fold together here without arithmetic of their own.
    /// </para>
    /// <para>
    /// What nothing could be measured on is carried as minus one rather than as nothing. The store
    /// refuses a condition that might be nothing inside the counting functions below, and a
    /// figure outside the range either measurement can legally take says "not observed" without
    /// being mistaken for an observation: attention is never negative and a depth is a percentage.
    /// </para>
    /// <para>
    /// Activity carrying no visitor key takes no part, on the same terms as a place list: it has
    /// not told us that somebody unidentifiable read a page, it has told us nothing about who was
    /// there, and a reading is a fact about a reader.
    /// </para>
    /// <para>
    /// Every report about a page counts towards the reading, whether or not the report announcing
    /// the delivery itself arrived. Reports travel by a transport that acknowledges nothing, from
    /// pages that are frequently in the act of being closed, and the whole arrangement is built so
    /// that a lost report costs nothing — insisting on the first one would break that for exactly
    /// the readings it was meant to protect.
    /// </para>
    /// <para>
    /// Asked of people alone, a reading is folded from the reports the verdicts on people cover,
    /// kept after identity has been settled. A page a person left open and reported on after the
    /// engine had judged the visit is measured for everybody and not for people.
    /// </para>
    /// </remarks>
    /// <param name="population">Whose readings are reduced.</param>
    /// <returns>The expressions, ending in <c>readings</c>.</returns>
    private static string Readings(Population population)
    {
        var kept = JudgedPeople.Among(KeptReports.Received, population);

        return $$"""
            WITH
                {{ReadingsReceived}}{{kept.Following}},
                readings AS
                (
                    SELECT
                        path,
                        toInt32(ifNull(max(engaged_ms), -1)) AS engaged_ms,
                        toInt16(ifNull(max(scroll_depth_percent), -1)) AS depth,
                        max(had_pointer_interaction = 'Yes' OR had_keyboard_interaction = 'Yes') AS interacted
                    FROM {{kept.Source}}
                    WHERE visitor_key != ''
                    GROUP BY visitor_key, path
                )
            """;
    }

    /// <summary>
    /// The visits that began in a window, each counted whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What counts as one visit is written once, in <see cref="VisitGrouping"/>, and is the same
    /// definition the detection engine is judging against — so a page named here as where visits
    /// began is where the visits on the list below it began.
    /// </para>
    /// <para>
    /// A visit belongs to the window it began in, however long it ran for, and is counted with every
    /// report it made (<see cref="KeptReports.Visits"/>). A visit whose last activity has not yet been
    /// left alone for a full idle timeout is dropped: its pages are still arriving, and counting one
    /// would report a reader two pages into a long article as somebody who read one page and left.
    /// </para>
    /// <para>
    /// Which pages a visit went to is settled in <see cref="VisitGrouping"/> as well, so the page a
    /// visit is recorded as beginning at is the page it arrived at, here and on the visit's own
    /// account of itself alike.
    /// </para>
    /// <para>
    /// Asked of people alone, a visit is kept by the identity its verdict is stored against
    /// (<see cref="JudgedPeople.VisitsAmong"/>), so the visits counted are the visits the engine judged
    /// were people, each as it stood when it was judged.
    /// </para>
    /// </remarks>
    /// <param name="population">Whose visits are rebuilt.</param>
    /// <returns>The expressions, ending in <c>reconstructed</c>.</returns>
    private static string ReconstructedVisits(Population population)
    {
        var kept = JudgedPeople.VisitsAmong(KeptReports.Visited, population);

        return $$"""
            WITH
                {{VisitsBegun}}{{kept.Following}},
                reconstructed AS
                (
                    SELECT
                        visit_started_at AS started_at,
                        max(server_ts) AS ended_at,
                        toInt64(countIf(opens_page)) AS page_count,
                        argMinIf(path, (server_ts, event_id), opens_page) AS entry_path,
                        argMaxIf(path, (server_ts, event_id), opens_page) AS exit_path
                    FROM {{kept.Source}}
                    GROUP BY visitor_key, visit_started_at
                    HAVING ended_at < fromUnixTimestamp64Milli({settled_ms:Int64}, 'UTC')
                )
            """;
    }

    /// <summary>The reports of the visits that began in a window, with the columns a visit's shape reads.</summary>
    private static readonly string VisitsBegun = KeptReports.Visits("event_id", "visitor_key", "server_ts", "path");

    /// <summary>
    /// The eight columns the account of what a visit was is read back from, in the order the reader
    /// takes them — the same order the opened visit's account is read in.
    /// </summary>
    /// <remarks>
    /// Held as the list itself because a listed visit is read back from these and then from the page
    /// it began on, and the eight have to stay the eight: one helper reads them from a listed
    /// visit's row and from an opened visit's alike. Written ahead of the two statements built from
    /// it, because static fields are set in the order they are written.
    /// </remarks>
    private static readonly string[] ContextColumns =
    [
        JudgedVisitDetails.Source,
        JudgedVisitDetails.SourceKind,
        JudgedVisitDetails.Country,
        JudgedVisitDetails.Town,
        JudgedVisitDetails.Network,
        JudgedVisitDetails.Device,
        JudgedVisitDetails.Browser,
        JudgedVisitDetails.System,
    ];

    /// <summary>
    /// The visit list, for a narrowing the stored verdicts answer on their own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The slice is taken first, from the verdicts alone, and the count of the whole narrowed
    /// window is worked out inside it before the slice is cut. The activity behind the visits on
    /// that page is then read from a day before the earliest of them began to a day after the latest
    /// of them ended, rebuilt into what each visit was, and joined on the identity the engine
    /// derives. The store writes the page out wherever it is named — once for the rows and once
    /// for each end of its span — which is three bounded, indexed reads of verdicts; the activity
    /// behind the page is rebuilt once.
    /// </para>
    /// <para>
    /// A left join, so a visit whose activity has aged out of the store is still listed, saying
    /// nothing about itself: every column the rebuild would have filled reads as empty, which is
    /// the answer the panel opened from that visit gives too. The rows are put back in order
    /// after the join, because a join keeps no promise about the order it hands rows on in.
    /// </para>
    /// </remarks>
    private static readonly string JudgedVerdicts = $$"""
        WITH
            page AS
            (
                SELECT
                    {{VerdictColumns(12)}},
                    toInt64(count() OVER ()) AS total_visits
                FROM
                {{OneVerdictPerVisit(8)}}
                {{VerdictConditions(8)}}
                ORDER BY started_at DESC, session_key
                LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            ),
            span AS
            (
                SELECT
                    toUnixTimestamp64Milli(min(started_at)) AS earliest_ms,
                    toUnixTimestamp64Milli(max(ended_at)) AS latest_ms
                FROM page
            ),
            {{JudgedVisitDetails.OfThePage}}
        SELECT
            {{VerdictColumns(4)}},
            total_visits,
            {{ListedVisitColumns(4)}}
        FROM page
        LEFT JOIN described USING (session_key)
        ORDER BY started_at DESC, session_key
        """;

    /// <summary>
    /// The visit list, for a narrowing that also asks what the visits themselves were.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The whole period is rebuilt in front of it, because a visit has to be described before it
    /// can be kept or dropped by what it was. The nine conditions only the visits themselves can
    /// answer are applied to that rebuild, and the verdicts are joined to what survives them — an
    /// inner join, which both keeps the visits asked for and carries what each of them was, so
    /// the period is rebuilt once and named once.
    /// </para>
    /// <para>
    /// The three conditions a verdict answers on its own stay on the outer selection, after each
    /// visit has been reduced to one verdict, so a visit is kept or dropped on the verdict a
    /// reader would be shown and the count still describes the narrowed list.
    /// </para>
    /// </remarks>
    private static readonly string JudgedVerdictsByDetail = $$"""
        WITH
            {{JudgedVisitDetails.Fragment}},
            narrowed AS
            (
                SELECT
                    session_key,
                    {{ListedVisitColumns(12)}}
                FROM described
                WHERE (empty({devices:Array(String)}) OR device IN {devices:Array(String)})
                  AND (empty({source_kinds:Array(String)}) OR from_kind IN {source_kinds:Array(String)})
                  AND (empty({browsers:Array(String)}) OR browser IN {browsers:Array(String)})
                  AND (empty({systems:Array(String)}) OR system_name IN {systems:Array(String)})
                  AND (empty({countries:Array(String)}) OR country IN {countries:Array(String)})
                  AND (empty({towns:Array(String)}) OR town IN {towns:Array(String)})
                  AND (empty({networks:Array(String)}) OR network IN {networks:Array(String)})
                  AND (empty({sources:Array(String)}) OR from_site IN {sources:Array(String)})
                  AND (empty({entry_pages:Array(String)}) OR entry_path IN {entry_pages:Array(String)})
            )
        SELECT
            {{VerdictColumns(4)}},
            toInt64(count() OVER ()) AS total_visits,
            {{ListedVisitColumns(4)}}
        FROM
        {{OneVerdictPerVisit(0)}} AS judged
        INNER JOIN narrowed USING (session_key)
        {{VerdictConditions(0)}}
        ORDER BY started_at DESC, session_key
        LIMIT {limit:UInt32} OFFSET {offset:UInt32}
        """;

    /// <summary>
    /// The fourteen columns a verdict is read back from, in the order the reader takes them.
    /// </summary>
    /// <param name="indent">The column the calling statement lays the list out at.</param>
    /// <returns>The columns, one per line.</returns>
    private static string VerdictColumns(int indent) =>
        Listed(
            indent,
            "session_key",
            "started_at",
            "ended_at",
            "page_count",
            "surfaces",
            "category",
            "strength",
            "ruleset_major",
            "ruleset_minor",
            "signal_codes",
            "signal_directions",
            "signal_weights",
            "signal_supporting",
            "signal_parameters");

    /// <summary>
    /// The nine columns a listed visit is read back from after its verdict: the eight its account is
    /// read from, in the order the reader takes them, and then the page it began on.
    /// </summary>
    /// <remarks>
    /// The page follows the account rather than joining it. The account is what a visit says of
    /// itself when it is opened, read from both rows by one helper; the page it began on is what a
    /// list needs beside each of its rows, where an opened visit lists every page it went to
    /// instead. It is the value the list is narrowed by when a reader asks for the visits that
    /// landed on a page, taken from the same rebuild, so a row and the filter beside it cannot name
    /// one page two ways.
    /// </remarks>
    /// <param name="indent">The column the calling statement lays the list out at.</param>
    /// <returns>The columns, one per line.</returns>
    private static string ListedVisitColumns(int indent) =>
        Listed(indent, [.. ContextColumns, JudgedVisitDetails.EntryPage]);

    /// <summary>Lays columns out one per line at a column, the first on the calling line.</summary>
    /// <param name="indent">The column the calling statement lays the list out at.</param>
    /// <param name="columns">The columns, each a fixed identifier written here and never by a caller.</param>
    /// <returns>The list.</returns>
    private static string Listed(int indent, params string[] columns) =>
        string.Join($",\n{new string(' ', indent)}", columns);

    /// <summary>
    /// A window's judged visits reduced to one verdict each, under the newest ruleset that judged
    /// it, as a selection to read from.
    /// </summary>
    /// <param name="indent">The column the calling statement places the opening bracket at.</param>
    /// <returns>The selection, ready to place at that column.</returns>
    private static string OneVerdictPerVisit(int indent)
    {
        var pad = new string(' ', indent);

        return $$"""
            (
            {{pad}}    SELECT *
            {{pad}}    FROM session_classifications
            {{pad}}    WHERE site_id = {site_id:UUID}
            {{pad}}      AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
            {{pad}}      AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
            {{pad}}    ORDER BY ruleset_major DESC, ruleset_minor DESC, classified_at DESC
            {{pad}}    LIMIT 1 BY session_key
            {{pad}})
            """;
    }

    /// <summary>
    /// The three conditions a verdict answers on its own, each empty set meaning "all of them".
    /// </summary>
    /// <param name="indent">The column the calling statement places the <c>WHERE</c> at.</param>
    /// <returns>The conditions, ready to place at that column.</returns>
    private static string VerdictConditions(int indent)
    {
        var pad = new string(' ', indent);

        return $$"""
            WHERE (empty({categories:Array(String)}) OR toString(category) IN {categories:Array(String)})
            {{pad}}  AND (empty({strengths:Array(String)}) OR toString(strength) IN {strengths:Array(String)})
            {{pad}}  AND page_count >= {least_pages:UInt32}
            """;
    }

    /// <summary>
    /// What each detail of a window's judged visits held, counted per visit.
    /// </summary>
    /// <remarks>
    /// The nine are unfolded from one array rather than laid end to end as nine selections, because
    /// the store writes a common table expression out again wherever it is named — so nine of them
    /// would rebuild every visit in the window nine times over.
    /// </remarks>
    private static readonly string VisitDetailCounts = $$"""
        WITH
            {{JudgedVisitDetails.Fragment}},
            judged AS
            (
                SELECT session_key
                FROM session_classifications
                WHERE site_id = {site_id:UUID}
                  AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                  AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
            ),
            detailed AS
            (
                SELECT
                    {{JudgedVisitDetails.EveryDetail(12)}} AS detail
                FROM described
                WHERE session_key IN (SELECT session_key FROM judged)
            )
        SELECT
            detail.1 AS kind,
            detail.2 AS value,
            toInt64(count()) AS visits
        FROM detailed
        GROUP BY kind, value
        ORDER BY kind, visits DESC, value
        LIMIT {most_values:UInt32} BY kind
        """;

    /// <summary>
    /// The campaigns a window's judged visits arrived from, each counted by what its visits were
    /// concluded to be.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The visits that began in the period are read whole (<see cref="KeptReports.Visits"/>), grouped
    /// as every other answer groups them, because a visit is joined to its verdict on the identity the
    /// engine derives, and an identity reproduced any other way matches nothing. Only the columns a
    /// campaign needs are read.
    /// </para>
    /// <para>
    /// A visit's campaign is the first report in it to name an advert (<see cref="PaidAdvert"/>), by
    /// when it was received and then by its identifier, so two reports in one millisecond settle the
    /// same way every time. Only page views carry a campaign, so the first report naming one is the
    /// first page view that did. A visit naming none holds four empty names, however many tags its
    /// links carried: a newsletter or a shared post is somewhere a visitor came from, not something
    /// paid for.
    /// </para>
    /// <para>
    /// Campaigns are placed by how many visits each brought and then by their names, and only the
    /// busiest are kept. The visits no advert brought are kept whatever their number, because they
    /// are not one of the campaigns being placed.
    /// </para>
    /// </remarks>
    private static readonly string CampaignCounts = $$"""
        WITH
            {{KeptReports.Visits(
                "event_id",
                "visitor_key",
                "server_ts",
                "campaign_source",
                "campaign_medium",
                "campaign_name",
                "ad_network")}},
            campaigned AS
            (
                SELECT
                    concat(visitor_key, ':', toString(toUnixTimestamp64Milli(visit_started_at))) AS session_key,
                    argMinIf(
                        (campaign_source, campaign_medium, campaign_name, ad_network),
                        (server_ts, event_id),
                        {{PaidAdvert}}) AS campaign
                FROM {{KeptReports.Visited}}
                GROUP BY visitor_key, visit_started_at
            ),
            verdicts_by_campaign AS
            (
                SELECT
                    campaign,
                    category,
                    toInt64(count()) AS visits
                FROM
                {{OneVerdictPerVisit(8)}} AS judged
                INNER JOIN campaigned USING (session_key)
                GROUP BY campaign, category
            ),
            totalled AS
            (
                SELECT
                    campaign,
                    category,
                    visits,
                    toUInt8(campaign = ('', '', '', '')) AS unattributed,
                    sum(visits) OVER (PARTITION BY campaign) AS campaign_visits
                FROM verdicts_by_campaign
            ),
            placed AS
            (
                SELECT
                    *,
                    dense_rank() OVER (PARTITION BY unattributed ORDER BY campaign_visits DESC, campaign) AS place
                FROM totalled
            )
        SELECT
            campaign.1 AS source,
            campaign.2 AS medium,
            campaign.3 AS name,
            campaign.4 AS network,
            category,
            visits,
            unattributed
        FROM placed
        WHERE unattributed OR place <= {limit:UInt32}
        ORDER BY unattributed, place, visits DESC, category
        """;

    /// <summary>
    /// Whether a page view names an advert somebody paid for, by the rule the most widely used
    /// analytics tool sorts its paid channels with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An advertising network's click identifier marks a paid click on its own, so a page view
    /// carrying one names an advert whatever its tags say. Otherwise it is the medium that says so:
    /// anything containing <c>cp</c> (<c>cpc</c>, <c>cpm</c>, <c>cpv</c>), <c>ppc</c>,
    /// <c>retargeting</c>, anything beginning <c>paid</c> (<c>paid_social</c>, <c>paid-search</c>),
    /// and the placements of a display advert — Google Analytics' paid search, social, shopping,
    /// video, other and display channels taken together. A campaign named <c>cross-network</c> is
    /// that tool's channel for Google's campaigns that run across every placement at once, and is
    /// paid too. Every comparison ignores case, as that tool's does.
    /// </para>
    /// <para>
    /// A medium of <c>email</c>, <c>social</c> or <c>referral</c>, a source alone such as the
    /// <c>utm_source=chatgpt.com</c> an assistant appends to the links it gives, and a test link
    /// name no advert, so the visits they bring are counted with everything else the window held.
    /// </para>
    /// <para>
    /// Static text: the pattern is a constant of this compiler, never a value from a request.
    /// </para>
    /// </remarks>
    private const string PaidAdvert = """
        ad_network != ''
                            OR match(campaign_medium, '(?i)^(.*cp.*|ppc|retargeting|paid.*|display|banner|expandable|interstitial)$')
                            OR positionCaseInsensitive(campaign_name, 'cross-network') > 0
        """;

    /// <summary>
    /// Compiles a question into a statement that reads none of the website's days from kept rows.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    /// <exception cref="NotSupportedException">The vocabulary has a case this compiler has not been taught.</exception>
    public static CompiledStatement Compile(TenantScope scope, AnalyticsQuery query) =>
        Compile(scope, query, KeptCoverage.Nothing);

    /// <summary>
    /// Compiles a question into a statement, reading the website's days from kept rows as far as the
    /// coverage allows.
    /// </summary>
    /// <remarks>
    /// Only the questions that count a window's reports or the visits that began in it read kept rows;
    /// every other question compiles as it would with nothing kept.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement and its bound values.</returns>
    /// <exception cref="NotSupportedException">The vocabulary has a case this compiler has not been taught.</exception>
    public static CompiledStatement Compile(TenantScope scope, AnalyticsQuery query, KeptCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(coverage);

        return CompileFromActivity(scope, query, coverage)
            ?? CompileAboutSources(scope, query, coverage)
            ?? CompileFromReadings(scope, query, coverage)
            ?? CompileFromVisits(scope, query, coverage)
            ?? CompileFromVerdicts(scope, query, coverage)
            ?? CompileFromNow(scope, query)
            ?? CompileFromKept(scope, query)
            ?? CompileAboutPosts(scope, query, coverage)
            ?? CompileAboutPages(scope, query, coverage)
            ?? throw new NotSupportedException($"No statement is defined for {query.GetType().Name}.");
    }

    /// <summary>
    /// Compiles a question about where a window's visitors came from, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// Read from activity as the other lists of a window's audience are, and kept together because the
    /// list of the crawlers among them is read from the same selections as the list of sources, so the
    /// one adds up to the row of the other it opens from.
    /// </remarks>
    private static CompiledStatement? CompileAboutSources(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            SiteSourcesQuery sources => CompileSiteSources(scope, sources, coverage.ForReports(sources.Range)),
            SiteSourceCrawlersQuery crawlers =>
                CompileSiteSourceCrawlers(scope, crawlers, coverage.ForReports(crawlers.Range)),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about what was kept of a website's months, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    private static CompiledStatement? CompileFromKept(TenantScope scope, AnalyticsQuery query) =>
        query is KeptMonthsQuery kept ? CompileKeptMonths(scope, kept) : null;

    /// <summary>
    /// Compiles a question about how a website's posts were read, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// A post's views are read as a website's whole record is: from what was kept month by month, and
    /// from the reports of the months nothing was kept of — the one by reading the kept months, the
    /// other by the arithmetic of the list of pages. The two questions about one post read the same two
    /// sources kept to that post's paths, and are the only ones that bind a path.
    /// </remarks>
    private static CompiledStatement? CompileAboutPosts(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            PostViewsQuery posts => CompilePostViews(scope, posts, coverage.ForReports(posts.Range)),
            KeptPostMonthsQuery postMonths => CompileKeptPostMonths(scope, postMonths),
            KeptPostViewsQuery postViews => CompileKeptPostViews(scope, postViews),
            PostSeriesQuery postSeries => CompilePostSeries(scope, postSeries, coverage.ForReports(postSeries.Range)),
            KeptMonthsOfPostQuery monthsOfPost => CompileKeptMonthsOfPost(scope, monthsOfPost),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about how every page of a website was viewed, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// A page's views are read as a post's are: from what was kept month by month, and from the reports of
    /// the months nothing was kept of — in one statement, so that the slice asked for is taken from the two
    /// added up.
    /// </remarks>
    private static CompiledStatement? CompileAboutPages(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            KeptPageMonthsQuery pageMonths => CompileKeptPageMonths(scope, pageMonths),
            AllPagesQuery pages =>
                CompileAllPages(scope, pages, coverage.ForReports(new TimeRange(pages.LiveFrom, pages.Range.To))),
            _ => null,
        };

    /// <summary>
    /// Reads a website's whole record, month by month, with what was kept of each finished month.
    /// </summary>
    /// <remarks>
    /// The figures for the people a month held are kept beside everybody's, on the same row and from
    /// the same count, so asking about people reads other columns rather than other rows — and reads
    /// no verdict and no report but the oldest, which only says where the record begins.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileKeptMonths(TenantScope scope, KeptMonthsQuery query) =>
        new(
            KeptCalendar.Statement(KeptFigureColumns[query.Population]),
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(ToParameter, query.Range.To.ToUnixTimeMilliseconds()),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
            ]);

    /// <summary>
    /// Reads the months a website's posts were kept for, up to the one running now.
    /// </summary>
    /// <remarks>
    /// Each month once, as its newest count would be read, and nothing of what was kept of it.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileKeptPostMonths(TenantScope scope, KeptPostMonthsQuery query)
    {
        const string sql = """
            SELECT month
            FROM consolidated_post_months
            WHERE site_id = {site_id:UUID}
              AND month <= toStartOfMonth(toDate(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'), {time_zone:String}))
            ORDER BY month, counted_at DESC
            LIMIT 1 BY month
            """;

        return new CompiledStatement(
            sql,
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(ToParameter, query.Range.To.ToUnixTimeMilliseconds()),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
            ]);
    }

    /// <summary>
    /// Adds up the pages delivered at each path kept for a website's posts, over the months kept before
    /// one.
    /// </summary>
    /// <remarks>
    /// Each month is read as its newest count and spread out into one row per path, then added up path by
    /// path. The figures for the people a month held are kept beside everybody's, on the same row and
    /// from the same count, so asking about people reads another column rather than other rows. No path
    /// is bound: a kept month holds the paths of the website's own posts and nothing else.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileKeptPostViews(TenantScope scope, KeptPostViewsQuery query) =>
        new(
            $"{KeptViewsByPath("consolidated_post_months", KeptViewColumns[query.Population], 0)}\nORDER BY path",
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(BeforeParameter, query.Before),
            ]);

    /// <summary>
    /// Reads the months a website's busiest pages were kept for, up to the one running now, and whether
    /// each left a page out.
    /// </summary>
    /// <remarks>
    /// Each month once, as its newest count would be read, and nothing of the pages kept in it. Whether it
    /// left a page out is read for everybody and for the people side by side, so the statement has one shape
    /// whoever the reading is for.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileKeptPageMonths(TenantScope scope, KeptPageMonthsQuery query)
    {
        const string sql = """
            SELECT
                month,
                left_out_page_views > 0 AS left_out,
                left_out_people_page_views > 0 AS people_left_out
            FROM consolidated_page_months
            WHERE site_id = {site_id:UUID}
              AND month <= toStartOfMonth(toDate(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'), {time_zone:String}))
            ORDER BY month, counted_at DESC
            LIMIT 1 BY month
            """;

        return new CompiledStatement(
            sql,
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(ToParameter, query.Range.To.ToUnixTimeMilliseconds()),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
            ]);
    }

    /// <summary>
    /// Lists one slice of every page of a website, with the views each had across the website's whole
    /// record, most viewed first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reports from the first instant of the month views are counted from the reports in to the moment
    /// of reading are counted exactly as the list of pages counts them, from
    /// <see cref="PostViewsStatement"/>; to each path's count is added what each month before that one kept
    /// of it, read as its newest count. Nothing a person can name reaches the count: the first instant and
    /// the month come from the store's own record of the website's months.
    /// </para>
    /// <para>
    /// A search is the bound words, each of which has to be found in a page's path as it is stored or in
    /// the path with its escaped letters written out — whatever their case, and only once the views of the
    /// path have been added up — so a page found by one word is found whole. The letters written out are
    /// worked out once for each path, ahead of the words, and anything they leave that is not text is read
    /// as the character that stands for what cannot be read. No search is no words, and every page holds
    /// every word of none.
    /// </para>
    /// <para>
    /// The pages that match are counted, and the most viewed of them gathered, in one pass over them: most
    /// viewed first, the path breaking a tie, so successive slices neither repeat a page nor skip one — as
    /// many as reach the end of the slice asked for, and never more than <see cref="AllPagesQuery.MostListed"/>.
    /// Gathering no more than a slice can reach holds that many pages however many match, where numbering
    /// every one of them would hold them all at once, in memory that cannot spill to disk. The first gathered
    /// is the most viewed, so a slice past the end, or further along than the list reaches, still says how
    /// many match and how often the most viewed was viewed. The bound is written into the statement as it is,
    /// so the approved statements change when it does.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="reading">Where the live part's days stop being read from kept rows.</param>
    /// <returns>
    /// The statement and its bound values. It answers one row: how many pages match, the views of the most
    /// viewed of them, nought where none does, and the page of the list asked for, each page as its views made
    /// negative and its path, so that the order they are gathered in is the list's. Only that page leaves the
    /// store, however far down the list it is.
    /// </returns>
    private static CompiledStatement CompileAllPages(TenantScope scope, AllPagesQuery query, KeptReading reading)
    {
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);
        var mostListed = AllPagesQuery.MostListed.ToString(CultureInfo.InvariantCulture);

        var sql = $$"""
            {{PostViewsStatement.Reported(query.Population)}},
                reported AS
                (
                    {{PostViewsStatement.ByPath(kept.Source, 8)}}
                ),
                kept_views AS
                (
                    {{KeptViewsByPath("consolidated_page_months", KeptViewColumns[query.Population], 8)}}
                ),
                viewed AS
                (
                    SELECT
                        path,
                        page_views
                    FROM
                    (
                        SELECT
                            path,
                            toInt64(sum(page_views)) AS page_views,
                            toValidUTF8(decodeURLComponent(path)) AS readable
                        FROM
                        (
                            SELECT path, page_views FROM reported
                            UNION ALL
                            SELECT path, page_views FROM kept_views
                        )
                        GROUP BY path
                    )
                    WHERE page_views > 0
                      AND arrayAll(
                          word -> positionCaseInsensitiveUTF8(path, word) > 0 OR positionCaseInsensitiveUTF8(readable, word) > 0,
                          {words:Array(String)})
                )
            SELECT
                matching,
                -tupleElement(busiest[1], 1) AS most_page_views,
                arraySlice(busiest, {offset:UInt32} + 1, {limit:UInt32}) AS shown
            FROM
            (
                SELECT
                    toInt64(count()) AS matching,
                    groupArraySorted(least({offset:UInt32} + {limit:UInt32}, {{mostListed}}))((-page_views, path)) AS busiest
                FROM viewed
            )
            """;

        return new CompiledStatement(
            sql,
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(FromParameter, query.LiveFrom.ToUnixTimeMilliseconds()),
                new QueryParameter(ToParameter, query.Range.To.ToUnixTimeMilliseconds()),
                new QueryParameter(BeforeParameter, query.KeptBefore),
                new QueryParameter(WordsParameter, query.Words.ToArray()),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Writes the pages delivered at each path kept in a table of months of paths, added up over the months
    /// kept before one, each month read as its newest count.
    /// </summary>
    /// <param name="table">The table. Written in this file and never supplied by a caller.</param>
    /// <param name="column">Which counts to read, from <see cref="KeptViewColumns"/>.</param>
    /// <param name="indent">
    /// Spaces the selection's lines after its first are laid out against, matching the depth the calling
    /// statement nests it at.
    /// </param>
    /// <returns>The selection, which binds <c>site_id</c> and <c>before</c>.</returns>
    private static string KeptViewsByPath(string table, string column, int indent)
    {
        var pad = new string(' ', indent);

        return $$"""
            SELECT
            {{pad}}    path,
            {{pad}}    toInt64(sum(views)) AS page_views
            {{pad}}FROM
            {{pad}}(
            {{pad}}    SELECT
            {{pad}}        month,
            {{pad}}        paths,
            {{pad}}        {{column}} AS counted
            {{pad}}    FROM {{table}}
            {{pad}}    WHERE site_id = {site_id:UUID}
            {{pad}}      AND month < {before:Date}
            {{pad}}    ORDER BY month, counted_at DESC
            {{pad}}    LIMIT 1 BY month
            {{pad}})
            {{pad}}ARRAY JOIN
            {{pad}}    paths AS path,
            {{pad}}    counted AS views
            {{pad}}GROUP BY path
            {{pad}}HAVING page_views > 0
            """;
    }

    /// <summary>
    /// Reads every month a website's posts were kept for, up to the one running now, with the pages
    /// delivered at one post's paths in each.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each month is read as its newest count first, and the post's paths are picked out of that count
    /// only then, so the count a month is read as is the count every other reading of the month reads.
    /// They are picked out of the arrays the month keeps rather than spread into a row each, so a month
    /// that kept no path at all — nobody read any post in it — is still a month, of nought.
    /// </para>
    /// <para>
    /// Whether the month kept any of the post's paths comes back beside the figure, with when it was
    /// counted: a month counted before the post was listed has nothing at its paths whoever read it. The
    /// figures for the people a month held are kept beside everybody's, on the same row and from the same
    /// count, so asking about people reads another column rather than other rows.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileKeptMonthsOfPost(TenantScope scope, KeptMonthsOfPostQuery query)
    {
        var sql = $$"""
            SELECT
                month,
                toInt64(arraySum(arrayMap(
                    (path, views) -> if(has({post_paths:Array(String)}, path), views, 0),
                    paths,
                    counted))) AS page_views,
                hasAny(paths, {post_paths:Array(String)}) AS named,
                counted_at,
                begins_at,
                ends_at,
                judged_to
            FROM
            (
                SELECT
                    month,
                    paths,
                    {{KeptViewColumns[query.Population]}} AS counted,
                    counted_at,
                    begins_at,
                    ends_at,
                    judged_to
                FROM consolidated_post_months
                WHERE site_id = {site_id:UUID}
                  AND month <= toStartOfMonth(toDate(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'), {time_zone:String}))
                ORDER BY month, counted_at DESC
                LIMIT 1 BY month
            )
            ORDER BY month
            """;

        return new CompiledStatement(
            sql,
            [
                new QueryParameter(StatementBindings.SiteId, scope.SiteId),
                new QueryParameter(ToParameter, query.Range.To.ToUnixTimeMilliseconds()),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
                new QueryParameter(PostPathsParameter, query.Paths.ToArray()),
            ]);
    }

    /// <summary>
    /// Counts the pages delivered at every path of a website over a window, by the arithmetic of the list
    /// of pages, for a website's posts to be read out of.
    /// </summary>
    /// <remarks>
    /// Written by <see cref="PostViewsStatement"/>, which the count of a month's posts for keeping is
    /// written by too. The paths asked about are neither part of the statement nor bound to it: they are
    /// what its answer is kept to as it is read.
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="reading">Where the window's days stop being read from kept rows.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompilePostViews(TenantScope scope, PostViewsQuery query, KeptReading reading) =>
        new(
            PostViewsStatement.Text(query.Population),
            PostViewsStatement.Bound(scope.SiteId, query.Range, query.Population, reading));

    /// <summary>
    /// What is read of a kept month, by who the question is about, in the order it comes back.
    /// </summary>
    /// <remarks>
    /// The best hour comes last, as the day it fell on, which hour of that day and its pages (ADR 0079).
    /// </remarks>
    /// <param name="prefix">What the columns kept for that population begin with, written here.</param>
    /// <returns>The columns.</returns>
    private static KeptColumn[] KeptFiguresOf(string prefix) =>
    [
        new("begins_at", "begins_at"),
        new("ends_at", "ends_at"),
        new("first_day", "first_day"),
        new("days_measured", "days_measured"),
        new($"{prefix}page_views", "page_views"),
        new($"{prefix}visitors", "visitors"),
        new($"{prefix}best_day", "best_day"),
        new($"{prefix}best_day_page_views", "best_day_page_views"),
        new($"{prefix}page_views_by_weekday", "page_views_by_weekday"),
        new($"{prefix}page_views_by_hour", "page_views_by_hour"),
        new("verdict_categories", "verdict_categories"),
        new("verdict_visits", "verdict_visits"),
        new("verdict_page_views", "verdict_page_views"),
        new("judged_to", "judged_to"),
        new($"{prefix}best_hour_day", "best_hour_day"),
        new($"{prefix}best_hour", "best_hour"),
        new($"{prefix}best_hour_page_views", "best_hour_page_views"),
    ];

    /// <summary>
    /// Compiles the count of what a set of sites delivered over a window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The one statement here that is not bound to an authorisation decision, because it answers
    /// nobody's question: the sites come from the control plane and the answer goes into the
    /// installation's own accounting. It is a separate entry point rather than another case in
    /// <see cref="Compile(TenantScope, AnalyticsQuery)"/> for exactly that reason — every statement
    /// reachable from a request takes its site from the scope, and a case that took one from the
    /// question instead would put an exception to that rule where somebody could reach it.
    /// </para>
    /// <para>
    /// It counts pages delivered through the same fragment the headline totals are built from, so
    /// a figure counted for accounting and a figure shown on a screen are the same arithmetic
    /// rather than two derivations that agree until they do not.
    /// </para>
    /// </remarks>
    /// <param name="window">Which sites, and which stretch of time.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileVolume(SiteVolumeWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var sql = $$"""
            WITH
                windowed AS
                (
                    SELECT site_id, kind, surface, path, visitor_key, correlation_id, server_ts
                    FROM events
                    WHERE site_id IN {site_ids:Array(UUID)}
                      AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                ),
                {{ReconciledEvents.ReconciliationPerSite}}
            SELECT
                site_id,
                toInt64(sum(page_views)) AS page_views
            FROM
            (
                SELECT
                    site_id,
                    visitor_key,
                    {{ReconciledEvents.DeliveredPageViews(8)}}
                FROM identified
                GROUP BY site_id, visitor_key, path
            )
            GROUP BY site_id
            ORDER BY site_id
            """;

        return new CompiledStatement(
            sql,
            [
                new QueryParameter(SiteIdsParameter, window.SiteIds.ToArray()),
                new QueryParameter(FromParameter, window.Range.From.ToUnixTimeMilliseconds()),
                new QueryParameter(ToParameter, window.Range.To.ToUnixTimeMilliseconds()),
            ]);
    }

    /// <summary>
    /// Compiles a question about what a window's traffic did, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// Every one of these reads raw activity and reconciles the two halves of the measurement
    /// before counting anything, which is why they are grouped together rather than by what they
    /// happen to return.
    /// </remarks>
    private static CompiledStatement? CompileFromActivity(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            OverviewQuery overview => CompileOverview(scope, overview, coverage.ForReports(overview.Range)),
            TimeSeriesQuery series => CompileTimeSeries(scope, series, coverage.ForReports(series.Range)),
            SitePagesQuery pages => CompileSitePages(scope, pages, coverage.ForReports(pages.Range)),
            SiteActionsQuery actions => CompileSiteActions(scope, actions),
            SiteLocationsQuery places => CompileSiteLocations(scope, places, coverage.ForReports(places.Range)),
            SiteDeviceKindsQuery devices => CompileSiteDeviceKinds(scope, devices, coverage.ForReports(devices.Range)),
            SiteSoftwareQuery software => CompileSiteSoftware(scope, software, coverage.ForReports(software.Range)),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about how a window's pages were read, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// These reduce a window to one row per reading first, and only the browser half of the
    /// measurement can answer them at all — so each carries how much of the window it could be
    /// taken from alongside what it found.
    /// </remarks>
    private static CompiledStatement? CompileFromReadings(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            SiteEngagementQuery engagement =>
                CompileSiteEngagement(scope, engagement, coverage.ForReports(engagement.Range)),
            SitePageEngagementQuery reading =>
                CompileSitePageEngagement(scope, reading, coverage.ForReports(reading.Range)),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about the visits a window held, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// Each of these counts visits rather than reports, which is what separates them from the questions
    /// answered out of stored verdicts: these keep step with the headline totals, and those wait for a
    /// visit to be judged. The shape and the flow of a window count the visits that began in it, read
    /// whole from the days kept of the website where they can be; the journey of one visit is worked out
    /// from that visit's own reports.
    /// </remarks>
    private static CompiledStatement? CompileFromVisits(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            SiteVisitShapeQuery shape => CompileSiteVisitShape(scope, shape, coverage.ForVisits(shape.Range)),
            SiteVisitFlowQuery flow => CompileSiteVisitFlow(scope, flow, coverage.ForVisits(flow.Range)),
            SiteVisitJourneyQuery journey => CompileSiteVisitJourney(scope, journey),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about what the engine concluded, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="coverage">Which of the website's days may be read from kept rows.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// <para>
    /// These begin from stored verdicts rather than from activity, so they see only visits that
    /// have been judged and answer for a slightly older window than the rest — which the interface
    /// states rather than papers over.
    /// </para>
    /// <para>
    /// Three of them then reach back into the activity behind those verdicts — the list for every
    /// row it shows, and the list, the facets and the campaigns for the whole period when what a
    /// visit was is what is being asked — because what a visit was is a different thing from what
    /// it was concluded to be and is not stored beside the verdict: the campaigns read it from the
    /// visits kept of the website's settled days where they can, and the list and the facets work it
    /// out from the activity.
    /// </para>
    /// </remarks>
    private static CompiledStatement? CompileFromVerdicts(
        TenantScope scope,
        AnalyticsQuery query,
        KeptCoverage coverage) =>
        query switch
        {
            TrafficBreakdownQuery breakdown => CompileTrafficBreakdown(scope, breakdown),
            TrafficSeriesQuery series => CompileTrafficSeries(scope, series),
            AiCrawlerVisitsQuery crawlers => CompileAiCrawlerVisits(scope, crawlers),
            JudgedSessionsQuery judged => CompileJudgedSessions(scope, judged),
            SiteVisitFacetsQuery facets => CompileSiteVisitFacets(scope, facets),
            SiteCampaignsQuery campaigns => CompileSiteCampaigns(scope, campaigns, coverage.ForVisits(campaigns.Range)),
            _ => null,
        };

    /// <summary>
    /// Compiles a question about the present moment, or nothing where it is not one.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement, or <see langword="null"/> where this is not one of these questions.</returns>
    /// <remarks>
    /// <para>
    /// These are the only statements here that read a stretch of activity and nothing on either
    /// side of it. Every other question about visitors rebuilds visits, and a visit has to be read
    /// from where it began, so those reach a full day back; these describe a few minutes, and a
    /// report outside them is not part of that description.
    /// </para>
    /// <para>
    /// They are asked again every few seconds while somebody is watching, which is what the narrow
    /// reading buys and what the time limit each of them carries protects.
    /// </para>
    /// </remarks>
    private static CompiledStatement? CompileFromNow(TenantScope scope, AnalyticsQuery query) =>
        query switch
        {
            SiteLiveVisitorsQuery visitors => CompileSiteLiveVisitors(scope, visitors),
            SiteLiveActivityQuery activity => CompileSiteLiveActivity(scope, activity),
            SiteLivePagesQuery pages => CompileSiteLivePages(scope, pages),
            SiteLiveTrailQuery trail => CompileSiteLiveTrail(scope, trail),
            _ => null,
        };

    /// <summary>
    /// Where each column of a reading about who is here sits, so the statement and the reader
    /// cannot drift.
    /// </summary>
    internal static class LiveVisitorColumn
    {
        /// <summary>The visitor's derived identity, after both halves were folded onto one key.</summary>
        public const int VisitorKey = 0;

        /// <summary>The first report from them inside the window.</summary>
        public const int FirstSeen = 1;

        /// <summary>The last.</summary>
        public const int LastSeen = 2;

        /// <summary>How many pages they were on during it.</summary>
        public const int PageCount = 3;

        /// <summary>The page they were on most recently.</summary>
        public const int CurrentPath = 4;

        /// <summary>The pages themselves, oldest first, capped at what the caller asked for.</summary>
        public const int Requests = 5;

        /// <summary>Which capture surfaces saw them.</summary>
        public const int Surfaces = 6;

        /// <summary>What they said they were.</summary>
        public const int UserAgent = 7;

        /// <summary>The language they asked for.</summary>
        public const int Language = 8;

        /// <summary>Widest viewport reported.</summary>
        public const int ViewportWidth = 9;

        /// <summary>Milliseconds the pages were in front of them, added up across the window.</summary>
        public const int EngagedMs = 10;

        /// <summary>Deepest point of any page that came into view, first screen included.</summary>
        public const int MaxScrollDepthPercent = 11;

        /// <summary>How many reports could see pointer activity.</summary>
        public const int PointerObserved = 12;

        /// <summary>How many of those saw some.</summary>
        public const int PointerSeen = 13;

        /// <summary>How many reports could see keyboard activity.</summary>
        public const int KeyboardObserved = 14;

        /// <summary>How many of those saw some.</summary>
        public const int KeyboardSeen = 15;

        /// <summary>How many reports could see an automation declaration.</summary>
        public const int WebDriverObserved = 16;

        /// <summary>How many of those carried one.</summary>
        public const int WebDriverSeen = 17;

        /// <summary>Routing number of the network they arrived over, or nought.</summary>
        public const int AutonomousSystem = 18;

        /// <summary>Who runs that network, as the routing registry names them.</summary>
        public const int NetworkOwner = 19;

        /// <summary>The company that vouches for the address they arrived from.</summary>
        public const int ConfirmedOperator = 20;

        /// <summary>The site that sent them.</summary>
        public const int SendingSite = 21;

        /// <summary>What kind of place that was.</summary>
        public const int SourceKind = 22;

        /// <summary>The country they arrived from.</summary>
        public const int Country = 23;

        /// <summary>The town within it.</summary>
        public const int Town = 24;

        /// <summary>Who runs the network, as this product names them.</summary>
        public const int Network = 25;

        /// <summary>The kind of device.</summary>
        public const int Device = 26;

        /// <summary>The browser.</summary>
        public const int Browser = 27;

        /// <summary>The operating system underneath it.</summary>
        public const int System = 28;

        /// <summary>Whether the window saw them arrive, as one or nought.</summary>
        public const int SeenArriving = 29;

        /// <summary>How many visitors the window held altogether, before the list was cut short.</summary>
        public const int VisitorsSeen = 30;

        /// <summary>How many of them a search engine sent, counted over all of them.</summary>
        public const int SentBySearch = 31;

        /// <summary>How many an AI assistant sent.</summary>
        public const int SentByAssistant = 32;

        /// <summary>How many a social network sent.</summary>
        public const int SentBySocial = 33;

        /// <summary>How many a link on any other site sent.</summary>
        public const int SentByLink = 34;
    }

    /// <summary>
    /// Gathers everyone seen in the last stretch of minutes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One row per visitor and none per visit. What a reader is asking is who is on the site, and a
    /// visit is a poor answer to that: a departure reported when a tab is finally dismissed reopens
    /// a visit whose reader left hours ago, and a reader with an old tab open has two of them
    /// running at once. Neither is somebody who is here. Which visitors opened a page in the last
    /// few minutes has no such trouble, and needs no visit boundaries to settle.
    /// </para>
    /// <para>
    /// Opened a page, rather than reported anything at all: a page left on a screen goes on
    /// reporting for as long as it stays there, and somebody whose only news is that is somebody
    /// who was here. <see cref="LiveActivity.OpenedAPage"/> says why at length, and is the same
    /// condition the pages being read are counted under.
    /// </para>
    /// <para>
    /// Every visitor is carried back with both accounts of themselves at once: the closed set the
    /// detection engine reasons about, and the separate set of facts a reader is shown. Asking twice
    /// would be two readings of the same minutes taken moments apart, which is how a screen comes to
    /// print a page count that disagrees with the pages beside it.
    /// </para>
    /// <para>
    /// The address the visitor arrived from is deliberately not among them. It is the one personal
    /// value on the row; the visit reconstruction carries it only to settle whose crawlers an
    /// address belongs to before the engine is asked anything, and there is no such question here —
    /// what a company publishes about its own machines was settled by the collector and travels as
    /// an answer.
    /// </para>
    /// <para>
    /// Where each page was reached from is read and not handed back either. It settles which site
    /// sent the visitor, as it does everywhere else, and whether the window saw them arrive at all;
    /// beyond those two answers nothing is said about it. The address a referring page reports
    /// carries whatever that page put in it — a search somebody typed, a token in a link — and a
    /// screen of who is here has no use for any of it.
    /// </para>
    /// <para>
    /// How many visitors there were is counted over every visitor the window holds opening a page
    /// rather than over the rows that fitted, so a busy site says how busy it is instead of
    /// describing the size of its own answer.
    /// </para>
    /// <para>
    /// How many of them each kind of site sent is counted over the same visitors in the same step,
    /// from the very value each row's own kind is read back from, so a figure and the rows it counts
    /// are one answer. It is counted where everybody is counted rather than beside the columns handed
    /// back: there the rows already carry every page each visitor was on, and a second window over
    /// them would hold all of that in memory once more before the list is cut short. Somebody nothing
    /// named a sender for is held as an empty text and falls under none of the four, so the four are
    /// not a breakdown of everybody.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteLiveVisitors(TenantScope scope, SiteLiveVisitorsQuery query)
    {
        var sql = $$"""
            WITH
                {{LiveActivity.WithSources(
                    LiveActivity.EveryVisitor,
                    "event_id",
                    "surface",
                    "visitor_key",
                    "correlation_id",
                    "server_ts",
                    "kind",
                    "path",
                    "referrer_domain",
                    "status_code",
                    "user_agent",
                    "language",
                    "viewport_width",
                    "engaged_ms",
                    "scroll_depth_percent",
                    "had_pointer_interaction",
                    "had_keyboard_interaction",
                    "declared_web_driver",
                    "country_code",
                    "city",
                    "autonomous_system",
                    "network_owner",
                    "confirmed_operator",
                    "device_class",
                    "browser_family",
                    "operating_system")}},
                gathered AS
                (
                    SELECT
                        visitor_key,
                        min(server_ts) AS first_seen,
                        max(server_ts) AS last_seen,
                        toUInt32(countIf(opens_page)) AS page_count,
                        {{LiveActivity.CurrentPage}} AS current_path,
                        groupArraySortedIf({max_requests:UInt32})(
                            (toUnixTimestamp64Milli(server_ts), path, status_code),
                            opens_page) AS requests,
                        groupUniqArray(toString(surface)) AS surfaces,
                        anyIf(user_agent, user_agent != '') AS user_agent,
                        anyIf(language, language != '') AS language,
                        max(viewport_width) AS viewport_width,
                        sumIf(page_engaged_ms, opens_page) AS engaged_ms,
                        max(scroll_depth_percent) AS max_scroll_depth_percent,
                        toUInt32(countIf(had_pointer_interaction != 'Unobserved')) AS pointer_observed,
                        toUInt32(countIf(had_pointer_interaction = 'Yes')) AS pointer_seen,
                        toUInt32(countIf(had_keyboard_interaction != 'Unobserved')) AS keyboard_observed,
                        toUInt32(countIf(had_keyboard_interaction = 'Yes')) AS keyboard_seen,
                        toUInt32(countIf(declared_web_driver != 'Unobserved')) AS web_driver_observed,
                        toUInt32(countIf(declared_web_driver = 'Yes')) AS web_driver_seen,
                        max(autonomous_system) AS autonomous_system,
                        anyIf(network_owner, network_owner != '') AS network_owner,
                        anyIf(confirmed_operator, confirmed_operator != '') AS confirmed_operator,
                        argMinIf(source_site, (server_ts, event_id), sending_host != '') AS from_site,
                        argMinIf(source_channel, (server_ts, event_id), sending_host != '') AS from_kind,
                        argMinIf(country_code, (server_ts, event_id), country_code != '') AS country,
                        argMinIf(city, (server_ts, event_id), city != '') AS town,
                        argMinIf(
                            toString(device_class),
                            (server_ts, event_id),
                            device_class != 'Unknown') AS device,
                        argMinIf(browser_family, (server_ts, event_id), browser_family != '') AS browser,
                        argMinIf(
                            operating_system,
                            (server_ts, event_id),
                            operating_system != '') AS system_name,
                        {{LiveActivity.SeenArriving(12)}} AS seen_arriving,
                        toUInt32(count() OVER ()) AS visitors_seen,
                        {{SentBy(SourceChannel.Search)}},
                        {{SentBy(SourceChannel.Assistant)}},
                        {{SentBy(SourceChannel.Social)}},
                        {{SentBy(SourceChannel.Link)}}
                    FROM present
                    GROUP BY visitor_key
                    HAVING {{LiveActivity.OpenedAPage}}
                )
            SELECT
                visitor_key,
                first_seen,
                last_seen,
                page_count,
                current_path,
                requests,
                surfaces,
                user_agent,
                language,
                viewport_width,
                engaged_ms,
                max_scroll_depth_percent,
                pointer_observed,
                pointer_seen,
                keyboard_observed,
                keyboard_seen,
                web_driver_observed,
                web_driver_seen,
                autonomous_system,
                network_owner,
                confirmed_operator,
                from_site,
                from_kind,
                country,
                town,
                {{NamedNetworks.From(4)}} AS network,
                device,
                browser,
                system_name,
                seen_arriving,
                visitors_seen,
                sent_by_search,
                sent_by_assistant,
                sent_by_social,
                sent_by_link
            FROM gathered
            ORDER BY last_seen DESC, visitor_key
            LIMIT {limit:UInt32}
            {{LiveActivity.WithinTheBeat}}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. SendingSites.Parameters(query.SiteDomain),
                .. NetworkNames(),
                new QueryParameter(MaxRequestsParameter, (uint)SiteLiveVisitorsQuery.MostRequests),
                new QueryParameter(LimitParameter, (uint)query.Limit),
            ]);
    }

    /// <summary>
    /// Counts how many of the visitors a reading of who is here gathers one kind of site sent.
    /// </summary>
    /// <remarks>
    /// Spelled from the catalogue's own function rather than typed out, so the kind counted is the
    /// one each row's <c>from_kind</c> reads back as and the one the catalogue binds as every
    /// sending site's kind. Both the spelling and the column name are fixed identifiers written in
    /// this assembly; nothing a caller or a visitor wrote takes part.
    /// </remarks>
    /// <param name="kind">
    /// The kind of site. Never <see cref="SourceChannel.Direct"/>, which the store holds as an empty
    /// text and which no visitor could therefore be counted under.
    /// </param>
    /// <returns>The column, named <c>sent_by_</c> followed by the kind's spelling.</returns>
    private static string SentBy(SourceChannel kind)
    {
        var spelling = TrafficSources.Spelling(kind);

        return $"toUInt32(countIf(from_kind = '{spelling}') OVER ()) AS sent_by_{spelling}";
    }

    /// <summary>
    /// Counts how much of a site was read in each minute of the last stretch of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every minute the window covers comes back, including the ones nothing happened in. A store
    /// answers only about minutes that produced a row, and a drawing built from those alone would
    /// close the gaps up and show a busy half hour where there was a quiet one — so the empty
    /// minutes are filled here, where the window is known, rather than reconstructed by whoever
    /// draws them.
    /// </para>
    /// <para>
    /// Counted over the whole window rather than over the visitors an answer had room for, because
    /// this describes the site and not a hundred of its readers. A page reported by both halves of
    /// the measurement is the one delivery it was, on the same terms as every other count of pages
    /// in this file.
    /// </para>
    /// <para>
    /// Each minute also says how many of its pages went to the visitors each kind of site sent, so the
    /// drawing can be kept to them the moment somebody keeps the list of who is here to them, without a
    /// second question (ADR 0082). A visitor's kind is read as the reading of who is here reads it —
    /// the earliest report in the window naming a sender, over the same reduction — so the minutes kept
    /// to a kind are the pages of the very visitors that kind counts.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteLiveActivity(TenantScope scope, SiteLiveActivityQuery query)
    {
        var sql = $$"""
            WITH
                {{SendingSites.Of(
                    LiveActivity.TheseMinutes,
                    "event_id",
                    "surface",
                    "visitor_key",
                    "correlation_id",
                    "server_ts",
                    "kind",
                    "path")}},
                {{ReconciledEvents.Reconciliation}},
                sent AS
                (
                    SELECT
                        visitor_key,
                        argMinIf(source_channel, (server_ts, event_id), sending_host != '') AS from_kind
                    FROM identified
                    WHERE {{LiveActivity.EveryVisitor}}
                    GROUP BY visitor_key
                ),
                delivered AS
                (
                    SELECT
                        toStartOfMinute(server_ts) AS minute,
                        visitor_key,
                        path,
                        {{ReconciledEvents.DeliveredPageViews(12)}}
                    FROM identified
                    GROUP BY minute, visitor_key, path
                )
            SELECT
                minute,
                toInt64(sum(page_views)) AS pages_read,
                {{PagesSentBy(SourceChannel.Search)}},
                {{PagesSentBy(SourceChannel.Assistant)}},
                {{PagesSentBy(SourceChannel.Social)}},
                {{PagesSentBy(SourceChannel.Link)}}
            FROM delivered
            LEFT JOIN sent USING (visitor_key)
            GROUP BY minute
            ORDER BY minute WITH FILL
                FROM toStartOfMinute(fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC'))
                TO toStartOfMinute(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')) + INTERVAL 1 MINUTE
                STEP INTERVAL 1 MINUTE
            {{LiveActivity.WithinTheBeat}}
            """;

        return new CompiledStatement(
            sql,
            [.. WindowParameters(scope, query.Range), .. SendingSites.Parameters(query.SiteDomain)]);
    }

    /// <summary>
    /// Counts how many of a minute's pages went to the visitors one kind of site sent.
    /// </summary>
    /// <remarks>
    /// Spelled from the catalogue's own function, on the terms of <see cref="SentBy"/>, so the kind a
    /// minute's pages are put under is the one the visitors who read them are counted under. Pages
    /// delivered to nobody a key names, or to somebody nothing named a sender for, join no kind and
    /// fall under none. Summed from each visitor's <c>page_views</c> in the minute, which is why the
    /// minute's own total is named <c>pages_read</c>: a total named <c>page_views</c> would be what
    /// that name meant here.
    /// </remarks>
    /// <param name="kind">The kind of site. Never <see cref="SourceChannel.Direct"/>.</param>
    /// <returns>The column, named <c>pages_read_sent_by_</c> followed by the kind's spelling.</returns>
    private static string PagesSentBy(SourceChannel kind)
    {
        var spelling = TrafficSources.Spelling(kind);

        return $"toInt64(sumIf(page_views, from_kind = '{spelling}')) AS pages_read_sent_by_{spelling}";
    }

    /// <summary>
    /// Counts the visitors on each page of a site in the last stretch of minutes, the page holding
    /// most first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every visitor the reading of who is here lists stands on one page — the page their most
    /// recent report named, which is the page printed beside their row — and the pages are counted
    /// by how many visitors stand on each. Gathered from the same population as that reading, on
    /// the same terms and under the same condition for being here at all, so the visitors across
    /// every page add up to the visitors seen; a list cut short at its cap falls short of that
    /// figure by exactly the visitors on the pages it left out.
    /// </para>
    /// <para>
    /// A report carrying no visitor key names nobody to place, and takes no part. How often pages
    /// were delivered is the minute-by-minute reading's question.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteLivePages(TenantScope scope, SiteLivePagesQuery query)
    {
        var sql = $$"""
            WITH
                {{LiveActivity.Window(
                    "event_id",
                    "surface",
                    "visitor_key",
                    "correlation_id",
                    "server_ts",
                    "kind",
                    "path")}},
                {{ReconciledEvents.Reconciliation}},
                gathered AS
                (
                    SELECT
                        visitor_key,
                        {{LiveActivity.CurrentPage}} AS current_path
                    FROM identified
                    WHERE {{LiveActivity.EveryVisitor}}
                    GROUP BY visitor_key
                    HAVING {{LiveActivity.OpenedAPage}}
                )
            SELECT
                current_path AS path,
                toInt64(count()) AS visitors
            FROM gathered
            GROUP BY path
            ORDER BY visitors DESC, path
            LIMIT {limit:UInt32}
            {{LiveActivity.WithinTheBeat}}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(LimitParameter, (uint)query.Limit),
            ]);
    }

    /// <summary>
    /// Reads back what one visitor has been doing in the last stretch of minutes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Its own statement rather than the visit reconstruction narrowed to one visitor, and the
    /// reasons are three. That statement is read from where a visit began until as long as one may
    /// last, clamped to the instant a verdict was written — which for a visit still under way is no
    /// upper bound at all, until a verdict appears and snaps it back. It reads forward with no
    /// reach-back, so a departure arriving from a stale tab is folded into whichever visit last
    /// arrived at that page, and can print an hour of reading against a page opened three minutes
    /// ago. And the page count beside it is taken over a different window again, so a panel built on
    /// it would say "three of four pages" for a reason that is nothing but a difference in timing.
    /// </para>
    /// <para>
    /// This reads the same stretch of minutes the visitor was listed from, so the trail and the row
    /// it was opened from are one reading of one window. A step is a page the visitor was on during
    /// it, gathered once however many reports described it and whichever surfaces sent them — which
    /// is exactly what the list counted, so the number of steps and the number beside the row agree
    /// by construction. Somebody who leaves a page and comes back to it inside the window is on one
    /// page here, because there are no visit boundaries in this question for "again" to mean
    /// anything against.
    /// </para>
    /// <para>
    /// Presses are laid alongside the pages rather than folded into them, on the same terms as the
    /// visit reconstruction: a page is every report about it reduced to one row, while somebody who
    /// pressed the same control twice pressed it twice. Where the two share an instant the page
    /// comes first, since a control cannot be operated on a page nobody has reached. A page nothing
    /// but a press was seen on is still a page, which is what a visitor who arrived before the
    /// window opened looks like.
    /// </para>
    /// <para>
    /// Nothing is established about the visitor here, and no catalogue is consulted. Where they
    /// were, what they were reading on and who sent them travel on the row this was opened from,
    /// settled over these same minutes; asking again would be a second reading taken moments later
    /// and free to disagree with the first. What nothing could be measured on is carried as minus
    /// one, on the same terms as the visit reconstruction and read back by the same code.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteLiveTrail(TenantScope scope, SiteLiveTrailQuery query)
    {
        var sql = $$"""
            WITH
                {{LiveActivity.Window(
                    "event_id",
                    "surface",
                    "visitor_key",
                    "correlation_id",
                    "server_ts",
                    "kind",
                    "path",
                    "status_code",
                    "engaged_ms",
                    "scroll_depth_percent",
                    "action_control",
                    "action_label",
                    "action_target",
                    "action_target_kind")}},
                {{ReconciledEvents.Reconciliation}},
                theirs AS
                (
                    SELECT *
                    FROM identified
                    WHERE visitor_key = {visitor_key:String}
                ),
                pages AS
                (
                    SELECT
                        min(server_ts) AS at,
                        toUInt8(0) AS press,
                        path,
                        toInt16(ifNull(max(status_code), -1)) AS status_code,
                        toInt32(ifNull(max(engaged_ms), -1)) AS engaged_ms,
                        toInt16(ifNull(max(scroll_depth_percent), -1)) AS depth,
                        '' AS label,
                        'Unknown' AS control,
                        '' AS target,
                        'None' AS target_kind
                    FROM theirs
                    GROUP BY path
                ),
                pressed AS
                (
                    SELECT
                        server_ts AS at,
                        toUInt8(1) AS press,
                        path,
                        toInt16(-1) AS status_code,
                        toInt32(-1) AS engaged_ms,
                        toInt16(-1) AS depth,
                        action_label AS label,
                        toString(action_control) AS control,
                        action_target AS target,
                        toString(action_target_kind) AS target_kind
                    FROM theirs
                    WHERE kind = 'Action'
                )
            SELECT
                at, press, path, status_code, engaged_ms, depth, label, control, target, target_kind
            FROM
            (
                SELECT * FROM pages
                UNION ALL
                SELECT * FROM pressed
            ) AS steps
            ORDER BY at, press, path
            LIMIT {limit:UInt32}
            {{LiveActivity.WithinTheBeat}}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(VisitorKeyParameter, query.VisitorKey),
                new QueryParameter(LimitParameter, (uint)query.Limit),
            ]);
    }

    /// <summary>
    /// Reduces a window to how its pages were actually read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The middle reading rather than the mean one. Attention has a long tail — a page left in
    /// front of somebody while they do something else, a reader who stops half way through and
    /// comes back — and a mean drags towards those until it describes an audience nobody in it
    /// resembles. The middle reading is one somebody actually had.
    /// </para>
    /// <para>
    /// How many readings could be measured is answered beside every figure, because only the
    /// browser half of the measurement observes any of this. A site measured solely from its own
    /// server has nothing to say here, and that is a different statement from a site whose readers
    /// did nothing — which is the distinction the whole product exists to keep.
    /// </para>
    /// <para>
    /// Depth is counted in quarters. It is measured against the document's height at the moment
    /// the reader stopped, and a page whose images arrive late is a different height a second
    /// later, so four bands say what a finer division could not honestly claim.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteEngagement(
        TenantScope scope,
        SiteEngagementQuery query,
        KeptReading reading)
    {
        var sql = $$"""
            {{Readings(query.Population)}}
            SELECT
                toInt64(count()) AS total_readings,
                toInt64(countIf(engaged_ms >= 0)) AS measured_readings,
                toInt32(quantileExactIf(0.5)(engaged_ms, engaged_ms >= 0)) AS median_engaged_ms,
                toInt64(countIf(interacted)) AS interacted_readings,
                toInt64(countIf(depth BETWEEN 0 AND 24)) AS reached_top,
                toInt64(countIf(depth BETWEEN 25 AND 49)) AS reached_quarter,
                toInt64(countIf(depth BETWEEN 50 AND 74)) AS reached_half,
                toInt64(countIf(depth >= 75)) AS reached_whole
            FROM readings
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Ranks a window's pages by how they were read, one slice at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only pages at least one reading could be measured on are on the list. A page seen solely by
    /// a reporter on the site's own server would otherwise sit among the rest wearing a nought,
    /// which reads as nobody staying rather than as nobody watching.
    /// </para>
    /// <para>
    /// The two figures about the whole window ride on every row as window functions, so they are
    /// worked out across every page before the slice is taken and stay still while somebody moves
    /// through the list — the same arrangement, and for the same reasons, as the busiest-pages
    /// list.
    /// </para>
    /// <para>
    /// The ordering is total: the chosen figure first, and the address breaks a tie, so successive
    /// slices neither repeat a row nor skip one.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSitePageEngagement(
        TenantScope scope,
        SitePageEngagementQuery query,
        KeptReading reading)
    {
        var ranked = RankingExpressions[query.Ranking];

        var sql = $$"""
            {{Readings(query.Population)}}
            SELECT
                path,
                measured,
                median_engaged_ms,
                median_depth,
                interacted,
                toInt64(count() OVER ()) AS total_pages,
                toInt32(max(median_engaged_ms) OVER ()) AS longest_median_engaged_ms
            FROM
            (
                SELECT
                    path,
                    toInt64(countIf(engaged_ms >= 0)) AS measured,
                    toInt32(quantileExactIf(0.5)(engaged_ms, engaged_ms >= 0)) AS median_engaged_ms,
                    toInt32(quantileExactIf(0.5)(depth, depth >= 0)) AS median_depth,
                    toInt64(countIf(interacted)) AS interacted
                FROM readings
                GROUP BY path
                HAVING measured > 0
            )
            ORDER BY {{ranked}} DESC, path
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts a window's finished visits, and how many of them were a single page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A single-page visit is counted rather than turned into a rate here, so that the share and
    /// the count on the screen are the same arithmetic. Pages per visit is left as the two figures
    /// it is made of for the same reason: one number is reported once and divided where it is
    /// shown, rather than derived twice and given two chances to disagree.
    /// </para>
    /// <para>
    /// Whether a single-page visit is a reader who found nothing or a reader who found exactly what
    /// they came for is not knowable from a page count, and this statement does not pretend
    /// otherwise. It is how long they stayed that separates the two, which is a different question
    /// and has its own answer.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteVisitShape(
        TenantScope scope,
        SiteVisitShapeQuery query,
        KeptReading reading)
    {
        var sql = $$"""
            {{ReconstructedVisits(query.Population)}}
            SELECT
                toInt64(count()) AS visits,
                toInt64(countIf(page_count = 1)) AS single_page_visits,
                toInt64(sum(page_count)) AS page_views
            FROM reconstructed
            """;

        return new CompiledStatement(
            sql,
            [
                .. VisitParameters(scope, query.Range, query.Boundaries),
                LongestVisit(),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts a window's finished visits, grouped by the page they began or ended on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Counted per visit rather than per page view: arriving somewhere is something that happens
    /// once, and counting it per view would rank a site's busiest page as its commonest doorway
    /// whether or not anybody arrived through it.
    /// </para>
    /// <para>
    /// The three figures about the whole window ride on every row as window functions, so they are
    /// worked out across every page before the slice is taken — the same arrangement, and for the
    /// same reasons, as the busiest-pages list.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteVisitFlow(
        TenantScope scope,
        SiteVisitFlowQuery query,
        KeptReading reading)
    {
        var position = PositionColumns[query.Position];

        var sql = $$"""
            {{ReconstructedVisits(query.Population)}}
            SELECT
                path,
                visits,
                toInt64(sum(visits) OVER ()) AS total_visits,
                toInt64(count() OVER ()) AS total_paths,
                toInt64(max(visits) OVER ()) AS most_visits
            FROM
            (
                SELECT
                    {{position}} AS path,
                    toInt64(count()) AS visits
                FROM reconstructed
                GROUP BY path
            )
            ORDER BY visits DESC, path
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. VisitParameters(scope, query.Range, query.Boundaries),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                LongestVisit(),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Reads back what one visit did, in the order it did it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The visit is found rather than looked up. Its identity says whose activity it is and when it
    /// began, so activity is read forward from that instant for one visitor and regrouped under the
    /// same definition of a visit as everything else — and the first visit that grouping produces
    /// is by construction the one asked for. Both parts of the identity travel as bound values.
    /// </para>
    /// <para>
    /// A step is one arrival at one page, not one page. A reader who comes back to an article later
    /// in the same visit was there twice, and folding the two together would report one long
    /// reading that never happened. Which arrival a report belongs to is settled in
    /// <see cref="VisitGrouping"/>, which is also what the visit's own page count is taken from.
    /// </para>
    /// <para>
    /// That alone would not make the two agree, and this is read up to the verdict's own last
    /// instant so that they do — see <see cref="SendingSites.ThePeriodUpToTheVerdict"/>. The engine
    /// judges a visit as soon as it is over and never returns to it, while activity keeps arriving,
    /// so the same expression over everything stored today answers a wider question than the one
    /// the verdict answered. What is shown here is the visit the verdict was about.
    /// </para>
    /// <para>
    /// What nothing could be measured on is carried as minus one, on the same terms as a reading
    /// list: it is outside the range any of these three can legally take, so it says "not observed"
    /// without being mistaken for an observation. Attention is never negative, a depth is a
    /// percentage, and no site answers a request with a status of minus one.
    /// </para>
    /// <para>
    /// Pages and presses are gathered separately and then laid end to end in time, because they are
    /// counted on different terms: a page is every report about one arrival folded into one row,
    /// while a press is a row of its own — somebody who pressed the same button twice pressed it
    /// twice. Where the two share an instant the page comes first, since a control cannot be
    /// operated on a page nobody has arrived at.
    /// </para>
    /// <para>
    /// Every row carries the same account of who the visit was — where it was sent from, where it
    /// was, whose network it was on, and what it was read with. It is settled once over the whole
    /// visit and repeated rather than answered by a second question, because a visit is opened by
    /// somebody pressing a row and two questions where one will do doubles that cost for an answer
    /// nobody can act on until both arrive. Each fact is taken as the first report that carried
    /// one: geography and software are resolved per report and a visit watched by both halves has
    /// reports that resolved neither.
    /// </para>
    /// <para>
    /// The network is named from the hosting catalogue, which is what the card ranking a window's
    /// networks and the filter narrowing a list to one of them both name it from. A visit opened
    /// out of that list has to agree with the row it was opened from, and a registry's own
    /// description is a different string for the same company.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteVisitJourney(TenantScope scope, SiteVisitJourneyQuery query)
    {
        var sql = $$"""
            WITH
                {{SendingSites.Of(
                    SendingSites.ThePeriodUpToTheVerdict,
                    "event_id",
                    "surface",
                    "visitor_key",
                    "correlation_id",
                    "server_ts",
                    "kind",
                    "path",
                    "status_code",
                    "engaged_ms",
                    "scroll_depth_percent",
                    "action_control",
                    "action_label",
                    "action_target",
                    "action_target_kind",
                    "country_code",
                    "city",
                    "autonomous_system",
                    "network_owner",
                    "device_class",
                    "browser_family",
                    "operating_system")}},
                {{ReconciledEvents.Reconciliation}},
                {{VisitGrouping.Of("visitor_key = {visitor_key:String}")}},
                stepped AS
                (
                    SELECT *
                    FROM opened
                    WHERE visit_ordinal = 0
                ),
                gathered AS
                (
                    SELECT
                        argMinIf(source_site, (server_ts, event_id), sending_host != '') AS from_site,
                        argMinIf(source_channel, (server_ts, event_id), sending_host != '') AS from_kind,
                        argMinIf(country_code, (server_ts, event_id), country_code != '') AS country,
                        argMinIf(city, (server_ts, event_id), city != '') AS town,
                        argMinIf(network_owner, (server_ts, event_id), network_owner != '') AS network_owner,
                        max(autonomous_system) AS autonomous_system,
                        argMinIf(
                            toString(device_class),
                            (server_ts, event_id),
                            device_class != 'Unknown') AS device,
                        argMinIf(browser_family, (server_ts, event_id), browser_family != '') AS browser,
                        argMinIf(
                            operating_system,
                            (server_ts, event_id),
                            operating_system != '') AS system_name
                    FROM stepped
                ),
                context AS
                (
                    SELECT
                        from_site,
                        from_kind,
                        country,
                        town,
                        {{NamedNetworks.From(12)}} AS network,
                        device,
                        browser,
                        system_name
                    FROM gathered
                ),
                pages AS
                (
                    SELECT
                        min(server_ts) AS at,
                        toUInt8(0) AS press,
                        path,
                        toInt16(ifNull(max(status_code), -1)) AS status_code,
                        toInt32(ifNull(max(engaged_ms), -1)) AS engaged_ms,
                        toInt16(ifNull(max(scroll_depth_percent), -1)) AS depth,
                        '' AS label,
                        'Unknown' AS control,
                        '' AS target,
                        'None' AS target_kind
                    FROM stepped
                    WHERE kind != 'Action'
                    GROUP BY path, page_ordinal
                ),
                pressed AS
                (
                    SELECT
                        server_ts AS at,
                        toUInt8(1) AS press,
                        path,
                        toInt16(-1) AS status_code,
                        toInt32(-1) AS engaged_ms,
                        toInt16(-1) AS depth,
                        action_label AS label,
                        toString(action_control) AS control,
                        action_target AS target,
                        toString(action_target_kind) AS target_kind
                    FROM stepped
                    WHERE kind = 'Action'
                )
            SELECT
                at, press, path, status_code, engaged_ms, depth, label, control, target, target_kind,
                from_site, from_kind, country, town, network, device, browser, system_name
            FROM
            (
                SELECT * FROM pages
                UNION ALL
                SELECT * FROM pressed
            ) AS steps
            CROSS JOIN context
            ORDER BY at, press, path
            LIMIT {limit:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. SendingSites.Parameters(query.SiteDomain),
                .. NetworkNames(),
                new QueryParameter(IdleParameter, (long)query.IdleTimeout.TotalSeconds),
                new QueryParameter(VisitorKeyParameter, query.Visit.VisitorKey),
                new QueryParameter(LimitParameter, (uint)query.Limit),
            ]);
    }

    /// <summary>
    /// Counts judged visits by what generated them.
    /// </summary>
    /// <remarks>
    /// Verdicts are kept per ruleset, so each visit is first reduced to the newest ruleset that
    /// has an opinion about it. Without that, improving the rules would double every number, and
    /// the same visit would be counted once as a person and once as a crawler. Reducing on the
    /// ruleset rather than on when the row was written also means judging an older ruleset again
    /// does not overturn what the current one concluded.
    /// </remarks>
    private static CompiledStatement CompileTrafficBreakdown(TenantScope scope, TrafficBreakdownQuery query)
    {
        const string sql = """
            SELECT
                category,
                strength,
                toInt64(count()) AS sessions,
                toInt64(sum(page_count)) AS page_views
            FROM
            (
                SELECT
                    session_key,
                    argMax(category, (ruleset_major, ruleset_minor, classified_at)) AS category,
                    argMax(strength, (ruleset_major, ruleset_minor, classified_at)) AS strength,
                    argMax(page_count, (ruleset_major, ruleset_minor, classified_at)) AS page_count
                FROM session_classifications
                WHERE site_id = {site_id:UUID}
                  AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                  AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                GROUP BY session_key
            )
            GROUP BY category, strength
            ORDER BY sessions DESC, category, strength
            """;

        return new CompiledStatement(sql, WindowParameters(scope, query.Range));
    }

    /// <summary>
    /// Counts judged visits by what generated them, bucket by bucket.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same reduction to one verdict per visit as <see cref="CompileTrafficBreakdown"/>, cut a
    /// second way. Every column is taken from that one ruleset's row, the bucket included, so a
    /// visit cannot be dated by one ruleset and counted by another.
    /// </para>
    /// <para>
    /// A visit falls whole into the bucket it began in, which is the column the store is
    /// partitioned and indexed on — so a window skips whole parts rather than reading and
    /// discarding them.
    /// </para>
    /// <para>
    /// The fill restarts for each category, because <c>category</c> is ordered ahead of the filled
    /// column and its value carries into the rows the fill invents. That is what makes every
    /// group's counts as long as the bucket list and in the same order, and it is also why a
    /// category the window never held is absent altogether rather than a run of zeroes.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileTrafficSeries(TenantScope scope, TrafficSeriesQuery query)
    {
        var holding = CalendarBuckets.Holding(
            query.Granularity,
            "argMax(started_at, (ruleset_major, ruleset_minor, classified_at))");

        var sql = $$"""
            SELECT
                category,
                {{CalendarBuckets.BeginningOf(query.Granularity, "calendar_bucket")}} AS bucket,
                sessions,
                page_views
            FROM
            (
                SELECT
                    category,
                    calendar_bucket,
                    toInt64(count()) AS sessions,
                    toInt64(sum(page_count)) AS page_views
                FROM
                (
                    SELECT
                        session_key,
                        argMax(category, (ruleset_major, ruleset_minor, classified_at)) AS category,
                        argMax(page_count, (ruleset_major, ruleset_minor, classified_at)) AS page_count,
                        {{holding}} AS calendar_bucket
                    FROM session_classifications
                    WHERE site_id = {site_id:UUID}
                      AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                    GROUP BY session_key
                )
                GROUP BY category, calendar_bucket
                ORDER BY category, calendar_bucket
                {{FilledBuckets(query.Granularity, 4)}}
            )
            ORDER BY category, bucket
            """;

        return new CompiledStatement(
            sql,
            [.. WindowParameters(scope, query.Range), new QueryParameter(TimeZoneParameter, scope.TimeZoneId)]);
    }

    /// <summary>
    /// Counts the judged visits AI crawlers made, by the company that confirmed each and the name
    /// each gave.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same reduction to one verdict per visit as <see cref="CompileTrafficBreakdown"/>, with
    /// every column taken from that one ruleset's row, so a visit cannot be counted under one
    /// ruleset's category and another's company.
    /// </para>
    /// <para>
    /// The company is read from the confirmation alone and never from the name the visit gave, so a
    /// visit nothing confirmed has none and is counted under its name. The purpose is read from the
    /// confirmation where there is one, because that is the purpose the verdict was decided on and a
    /// confirmed crawler need not have given a name at all; a claimed visit has only its name's. Every
    /// value was written by the classifier from its own catalogue; nothing here is text the visitor
    /// wrote. A verdict that holds neither reason reads as empty for each, which only a visit outside
    /// the two categories can, and the outer filter has already left those out.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileAiCrawlerVisits(TenantScope scope, AiCrawlerVisitsQuery query)
    {
        const string sql = """
            SELECT
                category,
                operator,
                crawler,
                purpose,
                toInt64(count()) AS sessions,
                toInt64(sum(page_count)) AS page_views
            FROM
            (
                SELECT
                    session_key,
                    argMax(category, (ruleset_major, ruleset_minor, classified_at)) AS category,
                    argMax(page_count, (ruleset_major, ruleset_minor, classified_at)) AS page_count,
                    argMax(
                        signal_parameters[indexOf(signal_codes, {confirmed_code:String})]['operator'],
                        (ruleset_major, ruleset_minor, classified_at)) AS operator,
                    argMax(
                        signal_parameters[indexOf(signal_codes, {declared_code:String})]['token'],
                        (ruleset_major, ruleset_minor, classified_at)) AS crawler,
                    argMax(
                        signal_parameters[
                            if(has(signal_codes, {confirmed_code:String}),
                               indexOf(signal_codes, {confirmed_code:String}),
                               indexOf(signal_codes, {declared_code:String}))]['purpose'],
                        (ruleset_major, ruleset_minor, classified_at)) AS purpose
                FROM session_classifications
                WHERE site_id = {site_id:UUID}
                  AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                  AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                GROUP BY session_key
            )
            WHERE toString(category) IN {categories:Array(String)}
            GROUP BY category, operator, crawler, purpose
            ORDER BY sessions DESC, category, operator, crawler, purpose
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(CategoriesParameter, AsStored(AiCrawlerCategories)),
                new QueryParameter(ConfirmedCodeParameter, SignalCodes.ConfirmedCrawler),
                new QueryParameter(DeclaredCodeParameter, SignalCodes.DeclaredCrawler),
            ]);
    }

    /// <summary>
    /// Returns individual judged visits, each with the evidence behind its verdict and what the
    /// visit itself was.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two statements rather than one, chosen by what the caller narrowed to. Every row carries
    /// what the visit was, and that is rebuilt from activity rather than stored — so the ordinary
    /// list rebuilds the visits on the page it is showing, bounded to that page's own span, while
    /// a list narrowed by what a visit was has to rebuild the whole period before it can narrow at
    /// all, and takes each row's account from that same rebuild rather than paying twice.
    /// </para>
    /// <para>
    /// Within each shape the text does not vary, which is what keeps one plan for the store to reuse
    /// and one statement to approve rather than one per combination somebody might ask for.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileJudgedSessions(TenantScope scope, JudgedSessionsQuery query) =>
        query.Narrowing.ReadsActivity
            ? CompileJudgedByDetail(scope, query)
            : CompileJudgedByVerdict(scope, query);

    /// <summary>
    /// The shape for a narrowing the stored verdicts answer on their own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reduced to one row per visit on the same terms as the breakdown, so a visit judged under
    /// two rulesets appears once, under the newer of them.
    /// </para>
    /// <para>
    /// How many visits the window holds altogether rides on every row as a window function, worked
    /// out across the whole deduplicated set before the slice is taken. Counting the rows returned
    /// instead would say a period held whatever a screenful happens to be, which is the figure that
    /// makes a list stop without admitting there is more behind it.
    /// </para>
    /// <para>
    /// The ordering is total — newest first, and the visit's own key breaks a tie — so successive
    /// slices neither repeat a visit nor skip one. Two visits beginning in the same millisecond are
    /// ordinary on a busy site, and without the tie-break they could swap places between one slice
    /// and the next and one of them would never be seen.
    /// </para>
    /// <para>
    /// What the caller narrowed to is applied <em>after</em> the reduction to one row per visit, so
    /// a visit is kept or dropped on the verdict a reader would be shown. Applied inside, a visit
    /// re-judged into a different category under newer rules would still be found by its old one.
    /// The count of the whole window is taken after the narrowing for the same reason: a list that
    /// says how far through it somebody is has to be counting the list they are looking at.
    /// </para>
    /// <para>
    /// The slice is taken first, from the verdicts alone; the activity behind it is then read from
    /// a day before the earliest visit on it began to a day after the latest one ended, and joined
    /// on the identity the engine derives. It is a left join: a visit whose activity has aged out
    /// is still listed, saying nothing about itself, which is the answer the panel opened from it
    /// gives too.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileJudgedByVerdict(TenantScope scope, JudgedSessionsQuery query) =>
        new(JudgedVerdicts, [.. VerdictNarrowing(scope, query), .. RebuildParameters(query)]);

    /// <summary>
    /// The shape for a narrowing that also asks what the visits themselves were.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rebuild in front, over the whole period, and the verdicts joined to the narrowed
    /// rebuild — which both keeps the visits asked for and describes them, so the period is
    /// rebuilt once and named once. The narrowing on the verdict still applies after each visit
    /// has been reduced to one, and the count still describes the list the reader is looking at.
    /// </para>
    /// <para>
    /// The nine conditions are written out whatever was asked for, each empty set meaning "all of
    /// them". A reader who picked one country and a reader who picked a country, a browser and a
    /// landing page send the store the same statement with different values in it.
    /// </para>
    /// <para>
    /// It is joined on the identity the detection engine derived, which is reproduced from activity
    /// rather than stored a second time. <see cref="JudgedVisitDetails"/> is where that is done and
    /// why.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileJudgedByDetail(TenantScope scope, JudgedSessionsQuery query) =>
        new(
            JudgedVerdictsByDetail,
            [
                .. VerdictNarrowing(scope, query),
                .. RebuildParameters(query),
                .. DetailNarrowing(query.Narrowing),
            ]);

    /// <summary>
    /// What the rebuild needs bound, which every shape of the list carries.
    /// </summary>
    /// <param name="query">The question.</param>
    /// <returns>The two catalogues, what counts as one visit, and how long a visit can be.</returns>
    private static QueryParameter[] RebuildParameters(JudgedSessionsQuery query) =>
    [
        .. SendingSites.Parameters(query.SiteDomain),
        .. NetworkNames(),
        new QueryParameter(IdleParameter, (long)query.IdleTimeout.TotalSeconds),
        LongestVisit(),
    ];

    /// <summary>
    /// Counts what each detail of a window's judged visits held.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One pass over the rebuild rather than nine. The store writes a common table expression out
    /// again wherever it is named, so nine selections laid end to end would each rebuild every visit
    /// in the window; laying the nine details out as an array and unfolding it costs one.
    /// </para>
    /// <para>
    /// Only visits that have been judged take part, and only those the rebuild could describe. A
    /// visit whose activity has already aged out has no details left to offer, and offering it as
    /// "nothing established" would be a claim about the visitor rather than about the store.
    /// </para>
    /// <para>
    /// Each detail keeps its commonest values and stops there, which is what makes the answer a
    /// list somebody can read rather than every page a busy site has ever served.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileSiteVisitFacets(TenantScope scope, SiteVisitFacetsQuery query) =>
        new(
            VisitDetailCounts,
            [
                .. WindowParameters(scope, query.Range),
                .. SendingSites.Parameters(query.SiteDomain),
                .. NetworkNames(),
                new QueryParameter(IdleParameter, (long)query.IdleTimeout.TotalSeconds),
                LongestVisit(),
                new QueryParameter(MostValuesParameter, (uint)SiteVisitFacetsQuery.MostValues),
            ]);

    /// <summary>
    /// Counts the campaigns a window's judged visits arrived from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One verdict per visit, under the newest ruleset that judged it, on the same terms as the
    /// list of visits — so a visit judged twice is counted once, as what a reader opening it would
    /// be told it was.
    /// </para>
    /// <para>
    /// An inner join, so a visit whose activity has aged out of the store is counted nowhere: what it
    /// arrived from cannot be read again, and counting it among the visits that named no campaign
    /// would be a claim about the visitor rather than about the store.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="reading">Where the window's days stop being read from kept rows.</param>
    /// <returns>The statement and its bound values.</returns>
    private static CompiledStatement CompileSiteCampaigns(
        TenantScope scope,
        SiteCampaignsQuery query,
        KeptReading reading) =>
        new(
            CampaignCounts,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(IdleParameter, (long)query.IdleTimeout.TotalSeconds),
                LongestVisit(),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                .. reading.Parameters(),
            ]);

    /// <summary>
    /// The window, the slice, and what was narrowed to among the things a verdict holds.
    /// </summary>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <returns>The values both shapes bind.</returns>
    private static QueryParameter[] VerdictNarrowing(TenantScope scope, JudgedSessionsQuery query) =>
    [
        .. WindowParameters(scope, query.Range),
        new QueryParameter(LimitParameter, (uint)query.Limit),
        new QueryParameter(OffsetParameter, (uint)query.Offset),
        new QueryParameter(CategoriesParameter, AsStored(query.Narrowing.Categories)),
        new QueryParameter(StrengthsParameter, AtLeast(query.Narrowing.LeastStrength)),
        new QueryParameter(LeastPagesParameter, (uint)query.Narrowing.LeastPages),
    ];

    /// <summary>
    /// What was narrowed to among the things the visit itself was, as the store spells them.
    /// </summary>
    /// <remarks>
    /// All nine, always, because the statement names all nine however few were asked for. An empty
    /// one is the question "all of them", and the statement says so rather than being assembled a
    /// second way.
    /// </remarks>
    /// <param name="narrowing">What the caller asked for.</param>
    /// <returns>The nine arrays.</returns>
    private static QueryParameter[] DetailNarrowing(VisitNarrowing narrowing) =>
    [
        new(DevicesParameter, AsStored(narrowing.Devices)),
        new(SourceKindsParameter, AsStored(narrowing.SourceKinds)),
        new(BrowsersParameter, narrowing.Browsers.ToArray()),
        new(SystemsParameter, narrowing.OperatingSystems.ToArray()),
        new(CountriesParameter, narrowing.Countries.ToArray()),
        new(TownsParameter, narrowing.Towns.ToArray()),
        new(NetworksParameter, narrowing.Networks.ToArray()),
        new(SourcesParameter, narrowing.Sources.ToArray()),
        new(EntryPagesParameter, narrowing.EntryPages.ToArray()),
    ];

    /// <summary>
    /// The conclusions asked for, named as the store spells them.
    /// </summary>
    /// <param name="categories">The conclusions.</param>
    /// <returns>The stored names.</returns>
    private static string[] AsStored(ImmutableArray<TrafficCategory> categories) =>
        [.. categories.Select(category => StoredNames.CategoryNames[category])];

    /// <summary>
    /// The kinds of device asked for, named as the rebuild holds them.
    /// </summary>
    /// <remarks>
    /// A device nothing established is held as an empty text rather than as the word the vocabulary
    /// spells it by. The rebuild carries the first report that said anything, and where none did
    /// there is nothing to carry — so asking for the visits nothing was established about is asking
    /// for the empty text, and reading a visit back performs the same mapping the other way round.
    /// </remarks>
    /// <param name="devices">The kinds of device.</param>
    /// <returns>The stored names.</returns>
    private static string[] AsStored(ImmutableArray<DeviceClass> devices) =>
        [.. devices.Select(device =>
            device == DeviceClass.Unknown ? string.Empty : StoredNames.DeviceClassNames[device])];

    /// <summary>
    /// The kinds of source asked for, named as the rebuild holds them.
    /// </summary>
    /// <remarks>
    /// A visit nothing sent is held as an empty text, on the same terms and for the same reason as
    /// a device nothing established. It is not "nobody sent them": it is "nothing said who did".
    /// </remarks>
    /// <param name="kinds">The kinds of source.</param>
    /// <returns>The stored names.</returns>
    private static string[] AsStored(ImmutableArray<SourceChannel> kinds) =>
        [.. kinds.Select(kind =>
            kind == SourceChannel.Direct ? string.Empty : TrafficSources.Spelling(kind))];

    /// <summary>
    /// The strengths that count as at least the one asked for, named as the store spells them.
    /// </summary>
    /// <remarks>
    /// Written out as a set rather than compared as a number, so the ordering of the bands stays a
    /// fact about this product's own enumeration and never a fact about which number the store
    /// happened to record each one under. Nothing asked for means every band, which is the same
    /// empty set the categories use.
    /// </remarks>
    /// <param name="least">The lowest band worth returning, or nothing for all of them.</param>
    /// <returns>The stored names, or an empty set.</returns>
    private static string[] AtLeast(EvidenceStrength? least) =>
        least is null
            ? []
            : [.. Enum.GetValues<EvidenceStrength>()
                .Where(strength => strength >= least.Value)
                .Select(strength => StoredNames.StrengthNames[strength])];

    /// <summary>
    /// Counts the headline totals, reading pages delivered rather than reports received.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reports are still totalled as they arrive, because that figure answers a different question
    /// — how much the site is being watched — and is not a claim about how much traffic there was.
    /// </para>
    /// <para>
    /// Asked of people alone, the same arithmetic runs over the reports the verdicts on people
    /// cover, kept after identity has been settled so a report the site's own server sent follows
    /// the person it was about.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileOverview(TenantScope scope, OverviewQuery query, KeptReading reading)
    {
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);

        var sql = $$"""
            WITH
                {{KeptReports.PageViews}}{{kept.Following}}
            SELECT
                toInt64(sum(page_views)) AS page_views,
                {{ReconciledEvents.Visitors}} AS visitors,
                toInt64(sum(reports)) AS events
            FROM
            (
                SELECT
                    visitor_key,
                    count() AS reports,
                    {{ReconciledEvents.DeliveredPageViews(8)}}
                FROM {{kept.Source}}
                GROUP BY visitor_key, path
            )
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts pages delivered, grouped by which page was delivered, one slice at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three figures about the whole window ride on every row: what was delivered altogether, how
    /// many addresses there were, and how much the busiest of them had. All three are window
    /// functions, so they are worked out across every address before the slice is taken and stay
    /// still while somebody moves through the list. Summing the rows instead would report the
    /// busiest page of a large site at several times the share it has, and measuring a bar against
    /// whatever led one slice would start every slice with a full one.
    /// </para>
    /// <para>
    /// Working them out takes a level of its own: the store refuses an aggregate inside a window
    /// function, so the per-page counts have to be finished before anything can be measured across
    /// them.
    /// </para>
    /// <para>
    /// The ordering is total — busiest first, and the address breaks a tie — so successive slices
    /// neither repeat a row nor skip one. Without the tie-break, two addresses with equal traffic
    /// could swap places between one slice and the next and one of them would never be seen.
    /// </para>
    /// <para>
    /// A path never enters this statement. It is grouped on and read back, which is the whole of
    /// what a hostile one can do here.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSitePages(TenantScope scope, SitePagesQuery query, KeptReading reading)
    {
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);

        var sql = $$"""
            WITH
                {{KeptReports.PageViews}}{{kept.Following}}
            SELECT
                path,
                page_views,
                visitors,
                toInt64(sum(page_views) OVER ()) AS total_page_views,
                toInt64(count() OVER ()) AS total_paths,
                toInt64(max(page_views) OVER ()) AS most_page_views
            FROM
            (
                SELECT
                    path,
                    toInt64(sum(page_views)) AS page_views,
                    {{ReconciledEvents.Visitors}} AS visitors
                FROM
                (
                    SELECT
                        path,
                        visitor_key,
                        {{ReconciledEvents.DeliveredPageViews(12)}}
                    FROM {{kept.Source}}
                    GROUP BY path, visitor_key
                )
                GROUP BY path
                HAVING page_views > 0
            )
            ORDER BY page_views DESC, path
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts presses, grouped by what was operated or by where it led, one slice at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No reconciliation. Only something running in the visitor's own browser can see a press, so
    /// there is exactly one account of each and nothing to fold together — which is why this reads
    /// activity directly rather than through the shared identity fragment the page counts need.
    /// </para>
    /// <para>
    /// The kind of control is read out as text so that both groupings answer with the same column
    /// type. Grouping by where a press led has no control to report, and says so in the same
    /// vocabulary rather than by leaving the column out of one of the two answers.
    /// </para>
    /// <para>
    /// The whole-window figures are carried past the slice by window functions over the finished
    /// per-row counts, because the store refuses an aggregate inside a window function. The
    /// ordering is total — most pressed first, then the name, then the kind — so successive slices
    /// neither repeat a row nor skip one.
    /// </para>
    /// <para>
    /// A control's name is written by whoever wrote the page, and a page may carry writing that
    /// somebody else put there. It is grouped on and read back, which is the whole of what a
    /// hostile one can do here.
    /// </para>
    /// <para>
    /// Asked of people alone, presses are kept by the verdict on the visit they were made in,
    /// joined on the key the browser reported them under — which is the key the verdict names,
    /// because only a browser can report a press. Still no reconciliation.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteActions(TenantScope scope, SiteActionsQuery query)
    {
        var shape = ActionShapes[query.Grouping];
        var kept = JudgedPeople.Among(Pressed, query.Population);

        var sql = $$"""
            WITH
                {{Pressed}} AS
                (
                    SELECT action_label, action_control, action_target, visitor_key, server_ts
                    FROM events
                    WHERE site_id = {site_id:UUID}
                      AND {{shape.Presses}}
                      AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                ){{kept.Following}}
            SELECT
                name,
                control,
                presses,
                visitors,
                toInt64(sum(presses) OVER ()) AS total_presses,
                toInt64(count() OVER ()) AS total_controls,
                toInt64(max(presses) OVER ()) AS most_presses
            FROM
            (
                SELECT
                    {{shape.Name}} AS name,
                    {{shape.Control}} AS control,
                    toInt64(count()) AS presses,
                    toInt64(uniqExactIf(visitor_key, visitor_key != '')) AS visitors
                FROM {{kept.Source}}
                GROUP BY name, control
            )
            ORDER BY presses DESC, name, control
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
            ]);
    }

    /// <summary>
    /// Counts visitors, grouped by where they were, one slice at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Counted per visitor rather than per page. A place is a fact about an audience, and ranking
    /// places by pages read would put whichever country browses most at the top of a list that
    /// claims to say where the readers are.
    /// </para>
    /// <para>
    /// Where a visitor was is settled once for the whole visitor, before anything is grouped. The
    /// two halves of the measurement resolve the address independently and one of them may have
    /// resolved nothing — a report forwarded by a site's own server carries whatever address that
    /// server passed on — so taking each report's own answer would split one reader in Pune into a
    /// reader in Pune and a reader nowhere. Any non-empty answer settles it for all their activity.
    /// </para>
    /// <para>
    /// Activity carrying no visitor key takes no part. It has not told us that somebody
    /// unidentifiable was somewhere; it has told us nothing about who was there, and a place list
    /// is a list of who was where.
    /// </para>
    /// <para>
    /// A place that resolved to nothing is a row rather than an omission. An install behind a
    /// proxy that does not pass the visitor's address through resolves nothing at all, and that
    /// has to be visible on the screen rather than showing as an empty list.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteLocations(
        TenantScope scope,
        SiteLocationsQuery query,
        KeptReading reading)
    {
        var place = PlaceColumns[query.Grouping];
        var country = PlaceCountryColumns[query.Grouping];
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);

        var sql = $$"""
            WITH
                {{PlacesReceived}}{{kept.Following}},
                located AS
                (
                    SELECT
                        visitor_key,
                        anyIf(country_code, country_code != '') AS country_code,
                        anyIf(city, city != '') AS city,
                        anyIf(network_owner, network_owner != '') AS network_owner,
                        max(autonomous_system) AS autonomous_system,
                        toInt64(sum(page_views)) AS page_views
                    FROM
                    (
                        SELECT
                            visitor_key,
                            path,
                            anyIf(country_code, country_code != '') AS country_code,
                            anyIf(city, city != '') AS city,
                            anyIf(network_owner, network_owner != '') AS network_owner,
                            max(autonomous_system) AS autonomous_system,
                            {{ReconciledEvents.DeliveredPageViews(16)}}
                        FROM {{kept.Source}}
                        WHERE visitor_key != ''
                        GROUP BY visitor_key, path
                    )
                    GROUP BY visitor_key
                    HAVING {{ReconciledEvents.OpenedAPage}}
                )
            SELECT
                place,
                country_code,
                visitors,
                page_views,
                toInt64(sum(visitors) OVER ()) AS total_visitors,
                toInt64(count() OVER ()) AS total_places,
                toInt64(max(visitors) OVER ()) AS most_visitors
            FROM
            (
                SELECT
                    {{place}} AS place,
                    {{country}} AS country_code,
                    toInt64(count()) AS visitors,
                    toInt64(sum(page_views)) AS page_views
                FROM located
                GROUP BY place, country_code
            )
            ORDER BY visitors DESC, place, country_code
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. CatalogueOfNetworks(query.Grouping),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts visitors, grouped by where they came from before they arrived.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Counted per visitor and settled once for the whole visitor, on exactly the terms a place
    /// list is. Only a visit's first page carries an address from anywhere else — every page after
    /// it was reached from the site itself — so taking each report's own answer would file one
    /// arrival from a search engine as one arrival from the search engine and a dozen from the
    /// site being measured.
    /// </para>
    /// <para>
    /// A visitor sent twice is settled on the first site that sent them, which is how every
    /// statement about a visit names where it came from, and settled whole: the row's name, the
    /// site and the address are read from that one arrival together. That is what lets a site's
    /// row and the list of its addresses count the same visitors, however the two are asked for.
    /// </para>
    /// <para>
    /// A list of addresses is a list of sites opened at one row, narrowed by
    /// <see cref="SiteSourcesQuery.Within"/> after the settling, so it holds exactly the visitors
    /// that row counted. Every row of every list says how many addresses its visitors were sent
    /// from, and which one where there was only one: a catalogued name such as Google Classroom
    /// then says where it came from without being opened.
    /// </para>
    /// <para>
    /// What counts as the site being measured is its registered address and anything below it,
    /// which is the rule the collector applies when it decides whose traffic a report is. A site
    /// reachable at two names, or spread across a documentation subdomain and a main one, would
    /// otherwise list itself as its own busiest source.
    /// </para>
    /// <para>
    /// That address is bound as a parameter rather than written into the statement. It is the
    /// only value in this file that comes from the control plane instead of from a fixed table of
    /// identifiers, and the two are kept apart on purpose.
    /// </para>
    /// <para>
    /// An arrival naming nowhere is the empty string, and is a row like any other. It is usually
    /// the largest row on the list, and dropping it would leave every share on the screen taken
    /// against a total that excluded most of the audience. The empty string means exactly that in
    /// all three groupings, which is what lets one aggregate settle a visitor's source whichever
    /// way the list is being read.
    /// </para>
    /// <para>
    /// Asked about everybody, a visitor the engine concluded was a crawler is a row of its own in
    /// every grouping, and not among those whose arrival named nowhere — see
    /// <see cref="JudgedCrawlers"/>. Its source, site and address are all set aside, so the row is
    /// told from the one beside it by its flag alone, and no list of a site's addresses holds it.
    /// </para>
    /// <para>
    /// <b>One site is one row whatever address it answered on.</b> A leading <c>www.</c> is cut,
    /// and the rest is reduced to the label in front of the public suffix — so <c>google.com</c>,
    /// <c>www.google.co.in</c> and <c>search.yahoo.co.jp</c> become <c>google</c>, <c>google</c>
    /// and <c>yahoo</c>, while an address the catalogue keeps apart, such as
    /// <c>classroom.google.com</c>, keeps a row of its own. Without it the busiest source of a
    /// site's traffic is spread over a dozen rows and appears on none of them at its real size.
    /// </para>
    /// <para>
    /// That reduction is also what makes the lookup safe against the referrer being written by
    /// whoever visited the site. Matching any label would let somebody who registers
    /// <c>google.attacker.test</c> file their traffic under Google's name on a stranger's
    /// dashboard; taking the label in front of the suffix gives <c>attacker</c>.
    /// </para>
    /// <para>
    /// The catalogue itself is bound as arrays rather than written into the statement, so what a
    /// reviewer reads here stays the shape of the question rather than a list of a hundred
    /// hostnames. It is applied here rather than stored at ingest deliberately: a
    /// correction to it re-answers every period a site has ever recorded, where a stored column
    /// would leave the same visit classified two ways depending on when it happened to arrive.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="reading">Where the window's days stop being read from kept rows.</param>
    /// <returns>The statement.</returns>
    private static CompiledStatement CompileSiteSources(TenantScope scope, SiteSourcesQuery query, KeptReading reading)
    {
        var crawlers = JudgedCrawlers.Among(query.Population);
        var narrowing = query.Within is null ? string.Empty : WithinOneSource;

        var sql = $$"""
            WITH
                {{SourcedVisitors(query.Grouping, query.Population, crawlers)}}
            SELECT
                source,
                site,
                visitors,
                page_views,
                addresses,
                only_address,
                crawler,
                toInt64(sum(visitors) OVER ()) AS total_visitors,
                toInt64(count() OVER ()) AS total_sources,
                toInt64(max(visitors) OVER ()) AS most_visitors
            FROM
            (
                SELECT
                    source,
                    site,
                    crawler,
                    toInt64(count()) AS visitors,
                    toInt64(sum(page_views)) AS page_views,
                    toInt64(uniqExactIf(address, address != '')) AS addresses,
                    if(addresses = 1, anyIf(address, address != ''), '') AS only_address
                FROM sourced{{narrowing}}
                GROUP BY source, site, crawler
            )
            ORDER BY visitors DESC, source, site, crawler
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        QueryParameter[] within = query.Within is null ? [] : [new QueryParameter(WithinParameter, query.Within)];

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. SendingSites.Parameters(query.SiteDomain),
                .. within,
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. crawlers.Parameters,
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// The selection a window's reports end in once each is given the site that sent it. Not named
    /// <c>sent</c>, which the list of sources already names the site each visitor was first sent by: a
    /// selection read through a join resolves a name the statement gives a column before the selection
    /// of the same name.
    /// </summary>
    private const string Referred = "referred";

    /// <summary>A window's reports with what each said about the page that sent it.</summary>
    private static readonly string SourcesReceived = KeptReports.Reports(
        "event_id",
        "kind",
        "surface",
        "path",
        "visitor_key",
        "server_ts",
        "referrer",
        "referrer_domain");

    /// <summary>
    /// The selections a list of sources is read from, ending in <c>sourced</c>: one row per visitor
    /// who opened a page in the window, with where they came from settled, whether they were a
    /// crawler, and how many pages they opened.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Shared by every list of sources and by the list of the crawlers among them, so the crawlers
    /// named on that list are exactly the visitors the row of crawlers counted.
    /// </para>
    /// <para>
    /// The site that sent a report is read from the report alone, so it is worked out once the
    /// window's reports have been read, kept and worked out alike (<see cref="SendingSites.After"/>).
    /// </para>
    /// </remarks>
    /// <param name="grouping">What a source is on the list being read.</param>
    /// <param name="population">Who the list is about.</param>
    /// <param name="crawlers">How crawlers are picked out for that population.</param>
    /// <returns>The selections, written to follow <c>WITH</c> and to be followed by a statement.</returns>
    private static string SourcedVisitors(
        SourceGrouping grouping,
        Population population,
        JudgedCrawlers.Picked crawlers)
    {
        var source = SourceExpressions[grouping];
        var sendingSite = SourceSiteExpressions[grouping];
        var kept = JudgedPeople.Among(Referred, population);
        var referred = SendingSites.After(
            KeptReports.Received,
            Referred,
            "event_id",
            "kind",
            "surface",
            "path",
            "visitor_key",
            "server_ts");

        return $$"""
            {{SourcesReceived}},
                {{referred}}{{kept.Following}}{{crawlers.Following}},
                sourced AS
                (
                    SELECT
                        visitor_key,
                        {{crawlers.Test}} AS crawler,
                        argMinIf(sent, sent_at, tupleElement(sent, 1) != '') AS settled,
                        if(crawler = 1, '', tupleElement(settled, 1)) AS source,
                        if(crawler = 1, '', tupleElement(settled, 2)) AS site,
                        if(crawler = 1, '', tupleElement(settled, 3)) AS address,
                        toInt64(sum(page_views)) AS page_views
                    FROM
                    (
                        SELECT
                            visitor_key,
                            path,
                            argMinIf(({{source}}, {{sendingSite}}, {{SendingAddress}}), (server_ts, event_id), sending_host != '') AS sent,
                            minIf((server_ts, event_id), sending_host != '') AS sent_at,
                            {{ReconciledEvents.DeliveredPageViews(16)}}
                        FROM {{kept.Source}}
                        WHERE visitor_key != ''
                        GROUP BY visitor_key, path
                    )
                    GROUP BY visitor_key
                    HAVING {{ReconciledEvents.OpenedAPage}}
                )
            """;
    }

    /// <summary>
    /// Counts the crawlers among a window's visitors, by their verdict, the name each went by and the
    /// company that confirmed it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The visitors the row of crawlers on a list of sources counts, read from the same selections,
    /// so the rows here add up to that row whichever list it was on — see
    /// <see cref="JudgedCrawlers.Named"/> for how each visitor is named. A list kept to people has no
    /// such row, so there is nothing to ask about them.
    /// </para>
    /// <para>
    /// Unpaged, and deliberately: a name is one of the catalogue's and a company one the catalogue
    /// can confirm, so the list is bounded by the catalogue rather than by the traffic.
    /// </para>
    /// </remarks>
    /// <param name="scope">The authorisation decision the statement is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="reading">Where the window's days stop being read from kept rows.</param>
    /// <returns>The statement.</returns>
    private static CompiledStatement CompileSiteSourceCrawlers(
        TenantScope scope,
        SiteSourceCrawlersQuery query,
        KeptReading reading)
    {
        var crawlers = JudgedCrawlers.Named();

        var sql = $$"""
            WITH
                {{SourcedVisitors(SourceGrouping.Kind, Population.Everybody, crawlers)}}
            SELECT
                toString(crawled.category) AS category,
                crawled.crawler_name AS crawler_name,
                crawled.crawler_operator AS crawler_operator,
                toInt64(count()) AS visitors,
                toInt64(sum(sourced.page_views)) AS page_views
            FROM sourced
            INNER JOIN crawled ON sourced.visitor_key = crawled.visitor_key
            GROUP BY category, crawler_name, crawler_operator
            ORDER BY visitors DESC, category, crawler_name, crawler_operator
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. SendingSites.Parameters(query.SiteDomain),
                .. crawlers.Parameters,
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts visitors, grouped by the kind of device they were on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Counted per visitor and settled once for the whole visitor, on exactly the terms a place
    /// list is: the two halves of the measurement read the device from a user agent each, and a
    /// report forwarded by a site's own server frequently carries none. Taking each report's own
    /// answer would split one reader on a phone into a reader on a phone and a reader on nothing.
    /// </para>
    /// <para>
    /// The kind is read out as text so that "not established" is the empty string here as it is
    /// everywhere else in the store, rather than a sixth name sitting in the same list as the five
    /// real ones.
    /// </para>
    /// <para>
    /// Unpaged, and deliberately: the answer is a closed set of five, so there is nothing to page
    /// through and no window function is needed to describe a window that is entirely on screen.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteDeviceKinds(
        TenantScope scope,
        SiteDeviceKindsQuery query,
        KeptReading reading)
    {
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);

        var sql = $$"""
            WITH
                {{DevicesReceived}}{{kept.Following}},
                equipped AS
                (
                    SELECT
                        visitor_key,
                        anyIf(device, device != '') AS device,
                        toInt64(sum(page_views)) AS page_views
                    FROM
                    (
                        SELECT
                            visitor_key,
                            path,
                            anyIf(toString(device_class), device_class != 'Unknown') AS device,
                            {{ReconciledEvents.DeliveredPageViews(16)}}
                        FROM {{kept.Source}}
                        WHERE visitor_key != ''
                        GROUP BY visitor_key, path
                    )
                    GROUP BY visitor_key
                    HAVING {{ReconciledEvents.OpenedAPage}}
                )
            SELECT
                device,
                toInt64(count()) AS visitors,
                toInt64(sum(page_views)) AS page_views
            FROM equipped
            GROUP BY device
            ORDER BY visitors DESC, device
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts visitors, grouped by the software they were using, one slice at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Settled once per visitor and counted per visitor, for the reasons the device list and the
    /// place list are, and carrying the whole window's figures past the slice for the reason the
    /// page list does.
    /// </para>
    /// <para>
    /// Nothing in these columns was written by a client. A browser names itself in a string
    /// anybody can invent, and what is stored is the word the engine's own catalogue answered
    /// with — so the set of values here is closed however many browsers are invented, and this
    /// statement groups on a column the way any other statement does.
    /// </para>
    /// </remarks>
    private static CompiledStatement CompileSiteSoftware(
        TenantScope scope,
        SiteSoftwareQuery query,
        KeptReading reading)
    {
        var column = SoftwareColumns[query.Grouping];
        var received = KeptReports.Reports("kind", "surface", "path", "visitor_key", column, "server_ts");
        var kept = JudgedPeople.Among(KeptReports.Received, query.Population);

        var sql = $$"""
            WITH
                {{received}}{{kept.Following}},
                equipped AS
                (
                    SELECT
                        visitor_key,
                        anyIf({{column}}, {{column}} != '') AS name,
                        toInt64(sum(page_views)) AS page_views
                    FROM
                    (
                        SELECT
                            visitor_key,
                            path,
                            anyIf({{column}}, {{column}} != '') AS {{column}},
                            {{ReconciledEvents.DeliveredPageViews(16)}}
                        FROM {{kept.Source}}
                        WHERE visitor_key != ''
                        GROUP BY visitor_key, path
                    )
                    GROUP BY visitor_key
                    HAVING {{ReconciledEvents.OpenedAPage}}
                )
            SELECT
                name,
                visitors,
                page_views,
                toInt64(sum(visitors) OVER ()) AS total_visitors,
                toInt64(count() OVER ()) AS total_names,
                toInt64(max(visitors) OVER ()) AS most_visitors
            FROM
            (
                SELECT
                    name,
                    toInt64(count()) AS visitors,
                    toInt64(sum(page_views)) AS page_views
                FROM equipped
                GROUP BY name
            )
            ORDER BY visitors DESC, name
            LIMIT {limit:UInt32} OFFSET {offset:UInt32}
            """;

        return new CompiledStatement(
            sql,
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(LimitParameter, (uint)query.Limit),
                new QueryParameter(OffsetParameter, (uint)query.Offset),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);
    }

    /// <summary>
    /// Counts one metric in buckets across a window, by the arithmetic the headline totals use.
    /// </summary>
    /// <remarks>
    /// Asked of people alone, it is the same buckets over the reports the verdicts on people
    /// cover, so the buckets add up to the headline asked of the same people.
    /// </remarks>
    private static CompiledStatement CompileTimeSeries(TenantScope scope, TimeSeriesQuery query, KeptReading reading) =>
        new(
            SeriesStatement(query.Granularity, query.Metric, query.Population, string.Empty),
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);

    /// <summary>
    /// Counts the pages delivered at one post in buckets across a window: the website's series of page
    /// views, kept to the post's paths.
    /// </summary>
    /// <remarks>
    /// The one line that keeps it to them is <see cref="KeptToThePostsPaths"/>, so each bucket is the
    /// post's row on the list of pages for the same stretch. The paths are bound as one array, and are
    /// the control plane's rather than a request's.
    /// </remarks>
    private static CompiledStatement CompilePostSeries(TenantScope scope, PostSeriesQuery query, KeptReading reading) =>
        new(
            SeriesStatement(query.Granularity, TimeSeriesMetric.PageViews, query.Population, KeptToThePostsPaths),
            [
                .. WindowParameters(scope, query.Range),
                new QueryParameter(TimeZoneParameter, scope.TimeZoneId),
                new QueryParameter(PostPathsParameter, query.Paths.ToArray()),
                .. PopulationParameters(query.Population),
                .. reading.Parameters(),
            ]);

    /// <summary>
    /// Writes a series of one measure in buckets across a window, by the arithmetic the headline totals
    /// use.
    /// </summary>
    /// <param name="granularity">How wide each bucket is.</param>
    /// <param name="metric">What each bucket counts.</param>
    /// <param name="population">Who the buckets count.</param>
    /// <param name="narrowing">
    /// Placed directly after the selection the buckets are counted from: nothing for the website's own
    /// series, and the line that keeps one post's to its paths. Written in this file and never by a
    /// caller.
    /// </param>
    /// <returns>
    /// The statement. It binds <c>site_id</c>, <c>from_ms</c>, <c>to_ms</c>, <c>time_zone</c>, whatever
    /// the narrowing names and, asked about people, <c>longest_visit_seconds</c>.
    /// </returns>
    private static string SeriesStatement(
        TimeGranularity granularity,
        TimeSeriesMetric metric,
        Population population,
        string narrowing)
    {
        var holding = CalendarBuckets.Holding(granularity, "server_ts");
        var measured = MetricExpressions[metric];
        var kept = JudgedPeople.Among(KeptReports.Received, population);

        return $$"""
            WITH
                {{KeptReports.PageViews}}{{kept.Following}}
            SELECT
                {{CalendarBuckets.BeginningOf(granularity, "calendar_bucket")}} AS bucket,
                value
            FROM
            (
                SELECT
                    calendar_bucket,
                    {{measured}} AS value
                FROM
                (
                    SELECT
                        {{holding}} AS calendar_bucket,
                        visitor_key,
                        {{ReconciledEvents.DeliveredPageViews(12)}}
                    FROM {{kept.Source}}{{narrowing}}
                    GROUP BY calendar_bucket, visitor_key, path
                )
                GROUP BY calendar_bucket
                ORDER BY calendar_bucket
                {{FilledBuckets(granularity, 4)}}
            )
            ORDER BY bucket
            """;
    }

    /// <summary>
    /// The fill a series ends in, which hands back every bucket of its window whether or not
    /// anything happened in it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A chart with holes in it is a chart every consumer repairs in the browser, each slightly
    /// differently. Bounded by the bucket the window opens in and the bucket holding its last
    /// instant, one millisecond before its exclusive end, so the series stops at the last bucket
    /// that could hold data: bounding it on the end instant itself would append an empty bucket
    /// whenever a window ends exactly on a boundary, and leave out the final partial bucket whenever
    /// it does not.
    /// </para>
    /// <para>
    /// Both bounds are named exactly as the counted buckets are, and the fill steps by those names —
    /// the website's local dates, or its hours — so every bucket it invents is one the store could
    /// have counted. The series puts each bucket at the instant it begins only afterwards, outside
    /// the fill; <see cref="CalendarBuckets"/> says why that order is what holds across a change of
    /// the clocks.
    /// </para>
    /// </remarks>
    /// <param name="granularity">How wide each bucket is.</param>
    /// <param name="indent">How far the clause is indented, so its lines line up under the first.</param>
    /// <returns>The clause, to follow an ordering that ends on the bucket as the calendar names it.</returns>
    private static string FilledBuckets(TimeGranularity granularity, int indent)
    {
        var pad = new string(' ', indent);
        var first = CalendarBuckets.Holding(granularity, "fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')");
        var last = CalendarBuckets.Holding(granularity, "fromUnixTimestamp64Milli({to_ms:Int64} - 1, 'UTC')");
        var step = CalendarBuckets.Step(granularity);

        return $"""
            WITH FILL
            {pad}    FROM {first}
            {pad}    TO {last} + {step}
            {pad}    STEP {step}
            """;
    }

    private static QueryParameter[] WindowParameters(TenantScope scope, TimeRange range) =>
        StatementBindings.Window(scope.SiteId, range);

    /// <summary>
    /// The catalogue of hosting networks, bound only where a statement names it.
    /// </summary>
    /// <remarks>
    /// Conditional because the other two place groupings never read it, and a statement carrying
    /// bound values it does not mention is harder to review than one that does not.
    /// </remarks>
    /// <param name="grouping">What the place list is grouped by.</param>
    /// <returns>The two arrays, or nothing where the grouping does not read them.</returns>
    private static QueryParameter[] CatalogueOfNetworks(LocationGrouping grouping) =>
        grouping == LocationGrouping.Network ? NetworkNames() : [];

    /// <summary>
    /// The catalogue of hosting networks, as the two arrays a statement that names one binds.
    /// </summary>
    /// <remarks>
    /// Written once because three statements name a network: the list that ranks the networks a
    /// window's visitors arrived over, the rebuild that lets a reader narrow a list of visits to
    /// one of them, and the account a single opened visit gives of itself.
    /// </remarks>
    /// <returns>The two arrays.</returns>
    private static QueryParameter[] NetworkNames() =>
    [
        new(HostingNumbersParameter, HostingNumbers),
        new(HostingNamesParameter, HostingNames),
    ];

    /// <summary>
    /// The window, plus what turns activity inside it into visits.
    /// </summary>
    /// <remarks>
    /// The idle timeout is bound rather than written into the statement, because it is a setting a
    /// self-hoster may change and every answer that mentions a visit has to be counting the same
    /// thing. Together with the instant a visit is treated as finished, it is the whole of what
    /// distinguishes these statements from the ones that only count reports.
    /// </remarks>
    private static QueryParameter[] VisitParameters(
        TenantScope scope,
        TimeRange range,
        VisitBoundaries boundaries) =>
    [
        .. WindowParameters(scope, range),
        new QueryParameter(IdleParameter, (long)boundaries.IdleTimeout.TotalSeconds),
        new QueryParameter(SettledParameter, boundaries.SettledBefore.ToUnixTimeMilliseconds()),
    ];

    /// <summary>How far either side of a period a statement reads; see <see cref="StatementBindings.LongestVisit"/>.</summary>
    /// <returns>The value.</returns>
    private static QueryParameter LongestVisit() => StatementBindings.LongestVisit();

    /// <summary>How far before the window verdicts are read; see <see cref="StatementBindings.Population"/>.</summary>
    /// <param name="population">Who the statement is asked about.</param>
    /// <returns>The value, or nothing.</returns>
    private static QueryParameter[] PopulationParameters(Population population) =>
        StatementBindings.Population(population);
}
