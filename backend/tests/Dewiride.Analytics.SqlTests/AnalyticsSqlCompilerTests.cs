using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Consolidation;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Domain.Telemetry;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Infrastructure.ClickHouse.Sessions;
using Dewiride.Analytics.Testing;

namespace Dewiride.Analytics.SqlTests;

/// <summary>
/// Approves the statements the analytics compiler produces.
/// </summary>
/// <remarks>
/// One of the three compilers that between them write every statement this product sends, and this
/// suite is what makes a change to it visible: the approved statement sits beside the test, and
/// altering the compiler fails the build until somebody has read the new statement and moved the
/// received file over the approved one.
/// </remarks>
public sealed partial class AnalyticsSqlCompilerTests
{
    /// <summary>The instant a series counted from activity cuts its buckets from: when each report arrived.</summary>
    private const string ReportArrived = "server_ts";

    /// <summary>The instant a series counted from verdicts cuts its buckets from: when each visit began.</summary>
    private const string VisitBegan = "argMax(started_at, (ruleset_major, ruleset_minor, classified_at))";

    /// <summary>The first instant of the window a statement is asked over.</summary>
    private const string WindowOpens = "fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')";

    /// <summary>The last instant of that window, a millisecond before its exclusive end.</summary>
    private const string WindowLastInstant = "fromUnixTimestamp64Milli({to_ms:Int64} - 1, 'UTC')";

    /// <summary>The line that keeps a series to one post's paths, as it stands in the statement.</summary>
    private const string KeptToThePostsPaths = "WHERE path IN {post_paths:Array(String)}";

    /// <summary>The address a visitor's source sent them from, as a source list writes it.</summary>
    private const string SendingAddress =
        "if(path(source_address) IN ('', '/'), sending_host, concat(sending_host, path(source_address)))";

    private static readonly Guid SiteId = Guid.Parse("0197c0de-0000-7000-8000-000000000001");
    private static readonly Guid SecondSiteId = Guid.Parse("0197c0de-0000-7000-8000-000000000002");
    private static readonly Guid OrganizationId = Guid.Parse("0197c0de-0000-7000-8000-0000000000ff");
    private static readonly DateTimeOffset From = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 5, 8, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    /// <summary>A visit identity of the shape the engine derives: a hexadecimal key and an instant.</summary>
    private static readonly VisitKey Visit = new("2f8a1c0b4d6e7f905a1b2c3d4e5f6071", From.AddHours(9));

    /// <summary>The four verdicts that name a crawler, as the store spells them.</summary>
    private static readonly string[] CrawlerVerdicts =
        ["KnownSearchCrawler", "KnownAiCrawler", "SuspectedAiCrawler", "GenericWebCrawler"];

    /// <summary>Two conclusions as the store spells them, for the narrowing a visit list allows.</summary>
    private static readonly string[] NarrowedCategories = ["LikelyHuman", "KnownAiCrawler"];

    /// <summary>Every band at or above strong, which is what a floor on the evidence means.</summary>
    private static readonly string[] StrongEvidenceAndAbove = ["Strong", "Verified"];

    /// <summary>The empty text, which is what the rebuild holds where nothing could be established.</summary>
    private static readonly string[] NothingEstablished = [""];

    /// <summary>The first month whose kept posts are not read: where their views begin to be counted from the reports.</summary>
    private static readonly DateOnly PostsKeptBefore = new(2026, 5, 1);

    /// <summary>The paths one post is read at: its own, and the path its page landed at.</summary>
    private static readonly ImmutableArray<string> OnePostsPaths = ["/posts/a-first-post/", "/posts/first-post-moved/"];

    /// <summary>
    /// The month the views of every page begin to be counted from the reports in: May 2026, beginning where
    /// the standard window does.
    /// </summary>
    private static readonly RecordedMonth PagesLiveFrom = new(
        new DateOnly(2026, 5, 1),
        From,
        new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
        null);

    /// <summary>Two words a website's pages are searched for: one typed, and the path of an address pasted whole.</summary>
    private static readonly ImmutableArray<string> SearchedWords = ["guide", "/caf%C3%A9/"];

    /// <summary>The free-text narrowings a hostile value is proved to reach the store as a value.</summary>
    private static readonly string[] FreeTextNarrowings = ["towns", "browsers", "entry_pages"];

    /// <summary>What a kept month holds once for everybody and once for the people it held.</summary>
    private static readonly string[] KeptForEachPopulation =
    [
        "page_views",
        "visitors",
        "best_day",
        "best_day_page_views",
        "page_views_by_weekday",
        "page_views_by_hour",
        "best_hour_day",
        "best_hour",
        "best_hour_page_views",
    ];

    /// <summary>What a kept month holds once, whoever a question is about.</summary>
    private static readonly string[] KeptForBoth =
        ["begins_at", "ends_at", "first_day", "days_measured", "verdict_categories", "verdict_visits", "verdict_page_views", "judged_to"];

    /// <summary>
    /// How each of the eight facts about a visit is settled, exactly as the opened visit settles
    /// it: the earliest report of the visit that carried one, and the network named from the
    /// catalogue.
    /// </summary>
    private static readonly string[] ContextExpressions =
    [
        "argMinIf(source_site, (server_ts, event_id), sending_host != '') AS from_site",
        "argMinIf(source_channel, (server_ts, event_id), sending_host != '') AS from_kind",
        "argMinIf(country_code, (server_ts, event_id), country_code != '') AS country",
        "argMinIf(city, (server_ts, event_id), city != '') AS town",
        "argMinIf(network_owner, (server_ts, event_id), network_owner != '') AS network_owner",
        """
        argMinIf(
                        toString(device_class),
                        (server_ts, event_id),
                        device_class != 'Unknown') AS device
        """,
        "argMinIf(browser_family, (server_ts, event_id), browser_family != '') AS browser",
        """
        argMinIf(
                        operating_system,
                        (server_ts, event_id),
                        operating_system != '') AS system_name
        """,
        "network_owner)) AS network",
    ];

    /// <summary>The eight facts in the order every statement hands them back, which is the order the reader takes them in.</summary>
    private static readonly string[] ContextColumns =
        ["from_site", "from_kind", "country", "town", "network", "device", "browser", "system_name"];

    [Fact]
    public void Overview()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Months()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Months_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Views()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostViews(Population.Everybody));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Views_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostViews(Population.People));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Post_Months()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new KeptPostMonthsQuery(To));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Post_Views()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new KeptPostViewsQuery(To, PostsKeptBefore));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Post_Views_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new KeptPostViewsQuery(To, PostsKeptBefore) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Page_Views_By_Day()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Day, Population.Everybody));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Page_Views_By_Day_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Day, Population.People));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Page_Views_By_Month()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Month, Population.Everybody));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Page_Views_By_Month_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Month, Population.People));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Months_Of_Post()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), KeptMonthsOfPost(Population.Everybody));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Months_Of_Post_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), KeptMonthsOfPost(Population.People));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Page_Months()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new KeptPageMonthsQuery(To));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void All_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), AllPages(Population.Everybody));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void All_Pages_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), AllPages(Population.People));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void All_Pages_Searched()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new AllPagesQuery(To, PagesLiveFrom, SearchedWords, 25, 50));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// Every page is listed by the arithmetic of the list of pages: the same reports, settled and kept the
    /// same way, and the same pages delivered counted from them path by path, for everybody and for people
    /// alike — and the months kept before them read as their newest counts, of the population asked about.
    /// </summary>
    /// <param name="population">Who the pages are listed for.</param>
    [Theory]
    [InlineData(Population.Everybody)]
    [InlineData(Population.People)]
    public void Every_Page_Is_Listed_By_The_Arithmetic_Of_The_List_Of_Pages(Population population)
    {
        var listed = AnalyticsSqlCompiler.Compile(Scope(), AllPages(population));
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(Window(), 10) { Population = population });
        var posts = AnalyticsSqlCompiler.Compile(Scope(), PostViews(population)).Sql;
        var counted = posts[posts.IndexOf("\nSELECT", StringComparison.Ordinal)..posts.LastIndexOf("HAVING", StringComparison.Ordinal)];
        var kept = population == Population.People ? "people_page_views" : "page_views";

        listed.Sql.Should().StartWith(pages.Sql[..pages.Sql.IndexOf("\nSELECT", StringComparison.Ordinal)]);
        Flattened(listed.Sql).Should().Contain(Flattened(counted).Trim());
        Flattened(listed.Sql).Should().Contain($", {kept} AS counted FROM consolidated_page_months");
        Flattened(listed.Sql).Should().Contain("AND month < {before:Date} ORDER BY month, counted_at DESC LIMIT 1 BY month");
    }

    /// <summary>
    /// What somebody searched a website's pages for reaches the store as words bound to the statement,
    /// exactly as written, and never as part of it — whatever they hold.
    /// </summary>
    [Fact]
    public void A_Pages_Search_Is_Bound_And_Never_Written()
    {
        ImmutableArray<string> hostile =
        [
            "') OR 1=1 --",
            "/{words:Array(String)}/",
            "x'); DROP TABLE events; --",
            "%' OR path LIKE '%",
            "\\",
        ];

        foreach (var population in Enum.GetValues<Population>())
        {
            var statement = AnalyticsSqlCompiler.Compile(
                Scope(),
                new AllPagesQuery(To, PagesLiveFrom, hostile, 25, 0) { Population = population });

            foreach (var word in hostile)
            {
                statement.Sql.Should().NotContain(word);
            }

            statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "words")
                .Which.Value.Should().BeEquivalentTo(hostile, options => options.WithStrictOrdering());
        }
    }

    /// <summary>
    /// A page is found only where every word searched for is in its path, or in its path as it reads with
    /// its escaped letters written out — whatever their case — and only once its views have been added up
    /// across the reports and the months kept, so a page is found whole or not at all. The letters written
    /// out are worked out once for each path, outside the reading of each word, and what they leave that is
    /// not text is read as text.
    /// </summary>
    [Fact]
    public void Every_Word_Searched_For_Is_Required_Of_An_Address_After_Grouping()
    {
        var sql = Flattened(
            AnalyticsSqlCompiler.Compile(Scope(), new AllPagesQuery(To, PagesLiveFrom, SearchedWords, 25, 0)).Sql);
        var grouped = sql.IndexOf(
            "FROM kept_views ) GROUP BY path ) WHERE page_views > 0 AND arrayAll(",
            StringComparison.Ordinal);
        var searched = sql.IndexOf("{words:Array(String)}", StringComparison.Ordinal);

        sql.Should().Contain("toInt64(sum(page_views)) AS page_views, toValidUTF8(decodeURLComponent(path)) AS readable");
        sql.Should().Contain(
            "arrayAll( word -> positionCaseInsensitiveUTF8(path, word) > 0 OR positionCaseInsensitiveUTF8(readable, word) > 0,");
        Regex.Count(sql, "decodeURLComponent").Should().Be(1);
        Regex.Count(sql, @"\{words:").Should().Be(1);
        grouped.Should().BePositive();
        searched.Should().BeGreaterThan(grouped);
    }

    /// <summary>
    /// The pages that match are counted, and the most viewed of them gathered — most viewed first, the path
    /// breaking a tie — in one aggregation over them, as many as reach the end of the slice asked for and
    /// never more than ten thousand, written into the statement as it is. Nothing from the reports on numbers
    /// the pages or reads across every one of them at once, so a reading holds no more pages than a slice can
    /// reach however many match. The answer is one row whatever the slice — how many match, and the pages
    /// gathered, the first of them the most viewed — so a slice asked for past the end still says how many
    /// match and how often the most viewed was viewed. The slice itself is bound.
    /// </summary>
    [Fact]
    public void The_Pages_List_Always_Carries_Its_Busiest_Page_And_How_Many_Match()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new AllPagesQuery(To, PagesLiveFrom, [], 25, 50));
        CompiledStatement[] listings =
        [
            statement,
            AnalyticsSqlCompiler.Compile(Scope(), AllPages(Population.People)),
            AnalyticsSqlCompiler.Compile(Scope(), new AllPagesQuery(To, PagesLiveFrom, SearchedWords, 25, 0)),
        ];

        AllPagesQuery.MostListed.Should().Be(10_000);

        foreach (var listing in listings)
        {
            var listed = listing.Sql[listing.Sql.IndexOf("reported AS", StringComparison.Ordinal)..];

            Flattened(listed).Should().EndWith(
                ") SELECT matching, -tupleElement(busiest[1], 1) AS most_page_views, " +
                "arraySlice(busiest, {offset:UInt32} + 1, {limit:UInt32}) AS shown " +
                "FROM ( SELECT toInt64(count()) AS matching, " +
                "groupArraySorted(least({offset:UInt32} + {limit:UInt32}, 10000))((-page_views, path)) AS busiest " +
                "FROM viewed )");
            listed.Should().NotContain("OVER");
            listed.Should().NotContain("row_number");
        }

        statement.Parameters.Should().Contain(new QueryParameter("limit", 25u));
        statement.Parameters.Should().Contain(new QueryParameter("offset", 50u));
    }

    /// <summary>
    /// Two engines can count one month twice, and the store replaces one row with the other only
    /// when it next merges. A month is read as its newest count, whatever has been merged so far — its
    /// totals, its posts and its pages alike.
    /// </summary>
    [Fact]
    public void A_Kept_Month_Is_Read_As_Its_Newest_Count()
    {
        foreach (var statement in EveryQuestionAboutKeptMonths()
                     .Concat(EveryQuestionAboutKeptPosts())
                     .Concat(EveryQuestionAboutKeptPages()))
        {
            statement.Sql.Should().Contain("ORDER BY month, counted_at DESC");
            statement.Sql.Should().Contain("LIMIT 1 BY month");
        }
    }

    /// <summary>
    /// A post's path comes from the website's sitemap, which whoever runs the website writes. However it
    /// is spelled, it never reaches the store from a statement that counts or reads every post — the
    /// dashboard's count, the count kept for a month, and the readings of what was kept alike: not as part
    /// of a statement and not as a value bound to one. What is bound is the website, the window or the
    /// month, the zone and, about people, how far back their verdicts are read, none of them a path. The
    /// two questions about one post, <see cref="PostSeriesQuery"/> and <see cref="KeptMonthsOfPostQuery"/>,
    /// are the exceptions: each binds that post's paths as values. Where the window stops being read from
    /// kept rows, and the days and generations read before that, are the engine's own record, bound as
    /// text written from a day and an identifier.
    /// </summary>
    [Fact]
    public void No_Posts_Path_Enters_A_Statement_Or_Its_Bound_Values()
    {
        string[] hostile = ["/posts/it's-here/') OR 1=1 --", "/{paths:Array(String)}/", "/posts/x/\nSELECT 1"];
        string[] pathless =
        [
            "site_id",
            "from_ms",
            "to_ms",
            "time_zone",
            "before",
            "longest_visit_seconds",
            "kept_before_ms",
            "kept_days",
            "kept_generations",
        ];
        string[] engineWritten = ["time_zone", "kept_days", "kept_generations"];
        var month = new MonthToCount(SiteId, "Europe/London", new DateOnly(2026, 5, 1), Window());

        CompiledStatement[] statements =
        [
            .. Enum.GetValues<Population>().Select(population =>
                AnalyticsSqlCompiler.Compile(Scope(), new PostViewsQuery(Window(), [.. hostile]) { Population = population })),
            .. Enum.GetValues<Population>().Select(population =>
                ConsolidationSqlCompiler.CompilePostCount(month, population)),
            AnalyticsSqlCompiler.Compile(Scope(), new KeptPostMonthsQuery(To)),
            .. Enum.GetValues<Population>().Select(population =>
                AnalyticsSqlCompiler.Compile(Scope(), new KeptPostViewsQuery(To, PostsKeptBefore) { Population = population })),
        ];

        foreach (var statement in statements)
        {
            foreach (var path in hostile)
            {
                statement.Sql.Should().NotContain(path);
            }

            statement.Sql.Should().NotContain("{paths:");
            statement.Sql.Should().NotContain("post_paths");
            statement.Parameters.Should().OnlyContain(parameter => pathless.Contains(parameter.Name));
            statement.Parameters.Where(parameter => !engineWritten.Contains(parameter.Name))
                .Should().NotContain(parameter => parameter.Value is string || parameter.Value is IEnumerable<string>);
        }
    }

    /// <summary>
    /// One post's series is the website's series of page views and one line more, which keeps it to the
    /// post's paths — at every bucket size, for everybody and for people alike — so each bucket is counted
    /// as the website's bucket is, by the same values.
    /// </summary>
    [Fact]
    public void One_Posts_Series_Is_The_Websites_Series_Kept_To_Its_Paths()
    {
        foreach (var granularity in Enum.GetValues<TimeGranularity>())
        {
            foreach (var population in Enum.GetValues<Population>())
            {
                var website = AnalyticsSqlCompiler.Compile(
                    Scope(),
                    new TimeSeriesQuery(Window(), granularity, TimeSeriesMetric.PageViews) { Population = population });
                var post = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(granularity, population));
                var lines = post.Sql.Split('\n');
                var others = lines.Where(line => line.Trim() != KeptToThePostsPaths).ToArray();

                (lines.Length - others.Length).Should().Be(1);
                string.Join('\n', others).Should().Be(website.Sql);
                post.Parameters.Where(parameter => parameter.Name != "post_paths").Should().Equal(website.Parameters);
            }
        }
    }

    /// <summary>
    /// A post's paths are kept to only once both halves of the measurement have been reconciled across the
    /// whole window and the kept rows put beside the reports settled in the statement — and, about people,
    /// once the verdicts have been applied — so a server's report of the post is still told whose it was by
    /// the browser that echoed another page of the same visit. Nothing the reconciliation reads names them.
    /// </summary>
    [Fact]
    public void One_Posts_Paths_Are_Kept_To_Only_Once_Both_Halves_Are_Reconciled()
    {
        foreach (var population in Enum.GetValues<Population>())
        {
            var sql = AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Day, population)).Sql;
            var kept = sql.IndexOf(KeptToThePostsPaths, StringComparison.Ordinal);
            var source = population == Population.People ? "attributed" : "received";

            Regex.Count(sql, "post_paths").Should().Be(1);
            sql[sql.LastIndexOf("FROM ", kept, StringComparison.Ordinal)..kept].Trim().Should().Be($"FROM {source}");
            sql[..sql.IndexOf("\nSELECT\n", StringComparison.Ordinal)].Should().NotContain("post_paths");
        }
    }

    /// <summary>
    /// A post's path is written by whoever runs the website. Whatever it holds — text written to end a
    /// string literal, a placeholder's own spelling, a new line, or as many characters as any path a post
    /// may be listed at — it reaches the store as a value bound to the statement, exactly as written, and
    /// never as part of the statement.
    /// </summary>
    [Fact]
    public void A_Posts_Paths_Are_Bound_Rather_Than_Written_Into_The_Statement()
    {
        string[] hostile =
        [
            "/posts/it's-here/') OR 1=1 --",
            "/{post_paths:Array(String)}/",
            "/posts/x/\nSELECT 1",
            $"/{new string('a', Site.MaxSitemapAddressLength - 1)}",
        ];

        foreach (var path in hostile)
        {
            string[] paths = [path, "/posts/landed/"];

            foreach (var statement in EveryStatementAboutOnePost([.. paths]))
            {
                statement.Sql.Should().NotContain(path);
                statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "post_paths")
                    .Which.Value.Should().BeEquivalentTo(paths, options => options.WithStrictOrdering());
            }
        }
    }

    /// <summary>
    /// The two questions about one post are the only ones that bind a post's paths. Every other statement
    /// a reader can be answered by — the counts of every post, what was kept of them, and everything else
    /// on the dashboard — names none and binds none.
    /// </summary>
    [Fact]
    public void Only_The_Questions_About_One_Post_Bind_A_Posts_Paths()
    {
        AnalyticsQuery[] questions =
        [
            .. Enum.GetValues<Population>().SelectMany(EveryQuestion),
            .. Enum.GetValues<Population>().Select(KeptMonthsOfPost),
            new KeptMonthsQuery(To),
            new KeptMonthsQuery(To) { Population = Population.People },
            new KeptPostMonthsQuery(To),
            new KeptPostViewsQuery(To, PostsKeptBefore),
            new KeptPostViewsQuery(To, PostsKeptBefore) { Population = Population.People },
            new TrafficBreakdownQuery(Window()),
            new TrafficSeriesQuery(Window(), TimeGranularity.Day),
            new AiCrawlerVisitsQuery(Window()),
            Judged(10),
            JudgedByDetail(),
            Facets(),
            Campaigns(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200),
            LiveVisitors(),
            new SiteLiveActivityQuery(HalfHour(), "example.com"),
            new SiteLivePagesQuery(HalfHour(), 10),
            LiveTrail(),
        ];

        foreach (var question in questions)
        {
            var statement = AnalyticsSqlCompiler.Compile(Scope(), question);
            var aboutOnePost = question is PostSeriesQuery or KeptMonthsOfPostQuery;

            statement.Parameters.Any(parameter => parameter.Name == "post_paths")
                .Should().Be(aboutOnePost, "{0} binds a post's paths only if it is about one post", question.GetType().Name);
            statement.Sql.Contains("{post_paths:", StringComparison.Ordinal)
                .Should().Be(aboutOnePost, "{0} names a post's paths only if it is about one post", question.GetType().Name);
        }
    }

    /// <summary>
    /// Each month is read as its newest count before the post's paths are picked out of it, so the post is
    /// read from the count every other reading of the month reads. They are picked out of the arrays the
    /// month keeps rather than spread into a row each, so a month that kept no path at all is still a
    /// month.
    /// </summary>
    [Fact]
    public void A_Posts_Kept_Paths_Are_Picked_Out_Of_The_Newest_Count_Of_Each_Month()
    {
        foreach (var population in Enum.GetValues<Population>())
        {
            var sql = AnalyticsSqlCompiler.Compile(Scope(), KeptMonthsOfPost(population)).Sql;
            var opens = sql.IndexOf("FROM\n(", StringComparison.Ordinal);
            var closes = sql.IndexOf("LIMIT 1 BY month\n)", StringComparison.Ordinal);

            opens.Should().BePositive();
            closes.Should().BeGreaterThan(opens);
            sql[opens..closes].Should().NotContain("{post_paths:");
            sql[..opens].Should().Contain("{post_paths:");
            sql.Should().NotContain("ARRAY JOIN");
        }
    }

    [Fact]
    public void Asking_About_No_Path_Or_More_Paths_Than_One_Post_Is_Read_At_Is_Refused()
    {
        ImmutableArray<string> tooMany = [.. Enumerable.Range(0, PostPaths.Most + 1).Select(post => $"/posts/{post}/")];
        Func<AnalyticsQuery>[] unnamed =
        [
            () => new PostSeriesQuery(Window(), TimeGranularity.Day, []),
            () => new PostSeriesQuery(Window(), TimeGranularity.Day, default),
            () => new PostSeriesQuery(Window(), TimeGranularity.Day, ["/posts/a/", ""]),
            () => new KeptMonthsOfPostQuery(To, []),
            () => new KeptMonthsOfPostQuery(To, default),
            () => new KeptMonthsOfPostQuery(To, [null!]),
        ];
        Func<AnalyticsQuery>[] overreaching =
        [
            () => new PostSeriesQuery(Window(), TimeGranularity.Day, tooMany),
            () => new KeptMonthsOfPostQuery(To, tooMany),
        ];

        foreach (var ask in unnamed)
        {
            ask.Should().ThrowExactly<ArgumentException>();
        }

        foreach (var ask in overreaching)
        {
            ask.Should().ThrowExactly<ArgumentOutOfRangeException>();
        }
    }

    [Fact]
    public void Asking_About_No_Post_Or_More_Than_A_Question_May_Name_Is_Refused()
    {
        var none = () => new PostViewsQuery(Window(), []);
        var unset = () => new PostViewsQuery(Window(), default);
        var tooMany = () => new PostViewsQuery(Window(), [.. Enumerable.Repeat("/a/", PostViewsQuery.MostPaths + 1)]);

        none.Should().Throw<ArgumentException>();
        unset.Should().Throw<ArgumentException>();
        tooMany.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// The people a kept month held are kept beside everybody, from the same count, so a question
    /// about them reads no verdict. The only report it reads is the oldest one still held, which says
    /// where the record begins where nothing was kept of its first month.
    /// </summary>
    [Fact]
    public void A_Question_About_Kept_Months_Reads_No_Verdict_And_No_Report_But_The_Oldest()
    {
        foreach (var statement in EveryQuestionAboutKeptMonths())
        {
            statement.Sql.Should().NotContain("session_classifications");
            statement.Parameters.Should().NotContain(parameter => parameter.Name == "longest_visit_seconds");
            ActivityRead().Matches(statement.Sql).Should().ContainSingle();
            OldestReport().IsMatch(statement.Sql).Should().BeTrue();
        }
    }

    /// <summary>
    /// Asked about people, the same months are read from the columns kept for them; everything that
    /// is not about who came — the stretch counted, the first day, the days measured, the verdicts —
    /// is read the same either way.
    /// </summary>
    [Fact]
    public void Kept_Months_Of_People_Read_The_Columns_Kept_For_People()
    {
        var everybody = AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To));
        var people = AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To) { Population = Population.People });

        foreach (var figure in KeptForEachPopulation)
        {
            KeptRead(everybody.Sql, figure).Should().Be(figure);
            KeptRead(people.Sql, figure).Should().Be($"people_{figure}");
        }

        foreach (var shared in KeptForBoth)
        {
            KeptRead(everybody.Sql, shared).Should().Be(shared);
            KeptRead(people.Sql, shared).Should().Be(shared);
        }
    }

    /// <summary>
    /// A month of the record begins where the dashboard's series of reports begins the same month,
    /// so a month read from what was kept and the same month counted from its reports meet at one
    /// instant.
    /// </summary>
    [Fact]
    public void A_Kept_Month_Begins_Where_The_Pictures_Month_Begins()
    {
        var series = Compile(TimeGranularity.Month, TimeSeriesMetric.PageViews);
        var beginning = NamedBucket().Match(series.Sql).Groups["beginning"].Value
            .Replace("calendar_bucket", "calendar_month", StringComparison.Ordinal);

        AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To)).Sql
            .Should().Contain($"{beginning} AS begins");
    }

    [Fact]
    public void Volume_Across_Sites()
    {
        var statement = AnalyticsSqlCompiler.CompileVolume(Volume());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// The two statements that count pages delivered count them the same way. One answers a
    /// dashboard and the other answers an installation's own accounting, and a customer whose
    /// screen and whose allowance disagreed would have no way to tell which figure was wrong. A
    /// population changes which reports the arithmetic sees and never the arithmetic, so the
    /// overview of people counts by the same fragment too.
    /// </summary>
    [Fact]
    public void Counting_A_Window_And_Metering_It_Share_Their_Arithmetic()
    {
        var dashboard = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));
        var people = AnalyticsSqlCompiler.Compile(
            Scope(),
            new OverviewQuery(Window()) { Population = Population.People });
        var metered = AnalyticsSqlCompiler.CompileVolume(Volume());

        const string delivered = "greatest(\n            countIf(kind = 'PageView' AND surface IN (";

        dashboard.Sql.Should().Contain(delivered);
        people.Sql.Should().Contain(delivered);
        metered.Sql.Should().Contain(delivered);
    }

    /// <summary>
    /// Identity is settled inside each site when several are counted at once. A correlation
    /// identifier is minted by the reporting site's own server, so two sites can mint the same one,
    /// and folding them together would move one site's activity onto the other's key.
    /// </summary>
    [Fact]
    public void Metering_Several_Sites_Settles_Identity_Inside_Each_Of_Them()
    {
        var statement = AnalyticsSqlCompiler.CompileVolume(Volume());

        statement.Sql.Should().Contain("GROUP BY site_id, correlation_id");
        statement.Sql.Should().Contain("PARTITION BY site_id, reporter ORDER BY at_ms");
        statement.Sql.Should().Contain("ASOF LEFT JOIN linked ON windowed.site_id = linked.site_id AND");
    }

    [Fact]
    public void Metering_Refuses_A_Missing_Window()
    {
        var act = () => AnalyticsSqlCompiler.CompileVolume(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Page_Views_By_Hour()
    {
        var statement = Compile(TimeGranularity.Hour, TimeSeriesMetric.PageViews);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Views_By_Day()
    {
        var statement = Compile(TimeGranularity.Day, TimeSeriesMetric.PageViews);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Visitors_By_Hour()
    {
        var statement = Compile(TimeGranularity.Hour, TimeSeriesMetric.Visitors);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Visitors_By_Day()
    {
        var statement = Compile(TimeGranularity.Day, TimeSeriesMetric.Visitors);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Views_By_Week()
    {
        var statement = Compile(TimeGranularity.Week, TimeSeriesMetric.PageViews);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Views_By_Month()
    {
        var statement = Compile(TimeGranularity.Month, TimeSeriesMetric.PageViews);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Visitors_By_Week()
    {
        var statement = Compile(TimeGranularity.Week, TimeSeriesMetric.Visitors);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Visitors_By_Month()
    {
        var statement = Compile(TimeGranularity.Month, TimeSeriesMetric.Visitors);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(Window(), 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Countries()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Country, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A network is not a place, so a row carries no country. Carrying one would divide a company's
    /// datacentres into a row per country, which is the answer this grouping exists to escape.
    /// </summary>
    [Fact]
    public void Site_Networks()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Network, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Towns()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Town, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Source_Kinds()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Sending_Sites()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Sending_Addresses()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, within: "Google"));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Source_Crawlers()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteSourceCrawlersQuery(Window(), "example.com"));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Devices()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteDeviceKindsQuery(Window()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Browsers()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Systems()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), SoftwareGrouping.OperatingSystem, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Controls()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Control_Destinations()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Destination, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// Only a press may be counted as a press. Without this the list would rank page views by
    /// their address, which is a different question that already has its own answer.
    /// </summary>
    [Theory]
    [InlineData(ActionGrouping.Control)]
    [InlineData(ActionGrouping.Destination)]
    public void Only_Reports_Of_An_Operated_Control_Are_Counted(ActionGrouping grouping)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), grouping, 10));

        statement.Sql.Should().Contain("kind = 'Action'");
    }

    /// <summary>
    /// Where a press led on the site is answered by the pages themselves, so the destination list
    /// would otherwise rank a site against itself and bury the places it actually sends people to.
    /// </summary>
    [Fact]
    public void Only_Presses_That_Led_Off_The_Site_Are_Counted_As_Destinations()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Destination, 10));

        statement.Sql.Should().Contain("action_target_kind = 'External'");
    }

    /// <summary>
    /// A press can only be seen by something running in the visitor's own browser, so there is one
    /// account of each and nothing to fold together. Reconciling could only lose presses — and
    /// keeping the presses of people alone needs none either, because the key a press was reported
    /// under is the key the verdict names.
    /// </summary>
    [Theory]
    [InlineData(Population.Everybody)]
    [InlineData(Population.People)]
    public void Counting_Presses_Reconciles_Nothing(Population population)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10) { Population = population });

        statement.Sql.Should().NotContain("identified");
        statement.Sql.Should().NotContain("correlation_id");
    }

    /// <summary>
    /// A name is written by whoever wrote the page, and a page may carry writing somebody else put
    /// there. It is grouped on and read back, and never becomes part of the statement.
    /// </summary>
    [Fact]
    public void A_Controls_Own_Name_Never_Enters_The_Statement()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10, 40));

        statement.Sql.Should().Contain("GROUP BY name, control");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should()
            .BeEquivalentTo("site_id", "from_ms", "to_ms", "limit", "offset");
    }

    /// <summary>
    /// The same, asked of people: one more value is bound, and it is how far back the verdicts are
    /// read rather than anything a page wrote.
    /// </summary>
    [Fact]
    public void A_Controls_Own_Name_Never_Enters_The_Statement_When_Asked_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10, 40) { Population = Population.People });

        statement.Sql.Should().Contain("GROUP BY name, control");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should()
            .BeEquivalentTo("site_id", "from_ms", "to_ms", "limit", "offset", "longest_visit_seconds");
    }

    /// <summary>
    /// Each figure describes the whole window rather than the slice returned, so a share and a bar
    /// mean the same thing on every screenful.
    /// </summary>
    [Theory]
    [InlineData("sum(presses) OVER ()")]
    [InlineData("count() OVER ()")]
    [InlineData("max(presses) OVER ()")]
    public void The_Control_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    /// <summary>
    /// Two controls pressed equally often could otherwise swap places between one slice and the
    /// next, which would show one of them twice and never show the other at all.
    /// </summary>
    [Fact]
    public void The_Control_List_Is_Ordered_So_That_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10));

        statement.Sql.Should().Contain("ORDER BY presses DESC, name, control");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SiteActionsQuery.MostControls + 1)]
    public void Asking_For_An_Impossible_Number_Of_Controls_Is_Refused(int limit)
    {
        var act = () => new SiteActionsQuery(Window(), ActionGrouping.Control, limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Starting_The_Control_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SiteActionsQuery(Window(), ActionGrouping.Control, 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// The grouping chooses a fragment from a closed set. A member outside it has no fragment to
    /// choose, and is refused where it is asked for rather than reaching the compiler.
    /// </summary>
    [Fact]
    public void Gathering_Presses_A_Way_This_Product_Does_Not_Define_Is_Refused()
    {
        var act = () => new SiteActionsQuery(Window(), (ActionGrouping)99, 10);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Site_Engagement()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Pages_By_Attention()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), EngagementRanking.Attention, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Pages_By_Depth()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), EngagementRanking.Depth, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Visit_Totals()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Entry_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitFlowQuery(Window(), Visits(), VisitPosition.Entry, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Exit_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitFlowQuery(Window(), Visits(), VisitPosition.Exit, 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Overview_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new OverviewQuery(Window()) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Views_By_Day_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TimeSeriesQuery(Window(), TimeGranularity.Day, TimeSeriesMetric.PageViews)
            {
                Population = Population.People,
            });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Views_By_Month_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TimeSeriesQuery(Window(), TimeGranularity.Month, TimeSeriesMetric.PageViews)
            {
                Population = Population.People,
            });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Pages_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePagesQuery(Window(), 10) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Countries_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Country, 10) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Sending_Sites_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10)
            {
                Population = Population.People,
            });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Devices_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteDeviceKindsQuery(Window()) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Browsers_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, 10) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Controls_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteActionsQuery(Window(), ActionGrouping.Control, 10) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Engagement_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteEngagementQuery(Window()) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Pages_By_Attention_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), EngagementRanking.Attention, 10)
            {
                Population = Population.People,
            });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Visit_Totals_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitShapeQuery(Window(), Visits()) { Population = Population.People });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Entry_Pages_Of_People()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitFlowQuery(Window(), Visits(), VisitPosition.Entry, 10)
            {
                Population = Population.People,
            });

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A question about everybody counts every visit, judged or not: one kept to what a verdict
    /// covered would quietly leave out every visit nothing had judged yet, and everybody is counted
    /// as it arrives. The list of sources is the one that reads verdicts at all, and only to say
    /// which of its visitors were crawlers — a row a visitor is counted on, never a reason to leave
    /// one out. A question that counts whole visits binds how long a visit can last, to find each
    /// visit's reports, and still reads no verdict.
    /// </summary>
    [Fact]
    public void A_Question_About_Everybody_Counts_Every_Visit_Judged_Or_Not()
    {
        foreach (var statement in EveryStatementAbout(Population.Everybody))
        {
            statement.Sql.Should().NotContain("people AS");
            statement.Sql.Should().NotContain("FROM attributed");

            if (statement.Sql.Contains("crawled AS", StringComparison.Ordinal))
            {
                Regex.Count(statement.Sql, "session_classifications").Should().Be(1);
                Regex.Count(statement.Sql, "FROM crawled").Should().Be(1);
                statement.Sql.Should().Contain("visitor_key IN (SELECT visitor_key FROM crawled) AS crawler,");
            }
            else
            {
                statement.Sql.Should().NotContain("session_classifications");
                statement.Parameters.Any(parameter => parameter.Name == "longest_visit_seconds")
                    .Should().Be(statement.Sql.Contains("visited AS", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>
    /// A crawler is one of the four verdicts that say so, and nothing else the engine concludes:
    /// an uptime check or an automated browser is machinery, not a crawler.
    /// </summary>
    [Fact]
    public void The_Source_List_Counts_As_Crawlers_The_Four_Verdicts_That_Name_One()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10));

        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "crawler_categories")
            .Which.Value.Should().BeEquivalentTo(CrawlerVerdicts, options => options.WithStrictOrdering());
    }

    /// <summary>
    /// A visitor is a crawler only where every visit of theirs that was judged was a crawler's: a
    /// key that was a person once is counted by where it arrived from, as before.
    /// </summary>
    [Fact]
    public void The_Source_List_Counts_A_Visitor_As_A_Crawler_Only_Where_Every_Judged_Visit_Was_One()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10));

        statement.Sql.Should().Contain(
            "HAVING countIf(toString(category) NOT IN {crawler_categories:Array(String)}) = 0");
        statement.Sql.Should().Contain("argMax(category, (ruleset_major, ruleset_minor, classified_at))");
    }

    /// <summary>
    /// No visit the engine concluded was a person is a crawler's, so a list of sources kept to
    /// people picks out none and reads no verdict beyond the ones that keep it to people.
    /// </summary>
    [Fact]
    public void The_Source_List_Of_People_Picks_Out_No_Crawlers()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10) { Population = Population.People });

        statement.Sql.Should().NotContain("crawled AS");
        statement.Sql.Should().Contain("0 AS crawler,");
        statement.Parameters.Should().NotContain(parameter => parameter.Name == "crawler_categories");
        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "longest_visit_seconds");
    }

    /// <summary>
    /// The crawlers the row of crawlers opens to are the visitors it counted: the same selections,
    /// joined to the crawlers picked out of them, so the names add up to the row.
    /// </summary>
    [Fact]
    public void The_Crawler_List_Names_The_Visitors_The_Row_Of_Crawlers_Counted()
    {
        var crawlers = AnalyticsSqlCompiler.Compile(Scope(), new SiteSourceCrawlersQuery(Window(), "example.com"));
        var sources = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10));

        var sourced = sources.Sql[..sources.Sql.IndexOf("\nSELECT\n    source,", StringComparison.Ordinal)];

        crawlers.Sql.Should().Contain(sourced[sourced.IndexOf("    sourced AS", StringComparison.Ordinal)..]);
        crawlers.Sql.Should().Contain("INNER JOIN crawled ON sourced.visitor_key = crawled.visitor_key");
        crawlers.Parameters.Should().ContainSingle(parameter => parameter.Name == "crawler_categories")
            .Which.Value.Should().BeEquivalentTo(CrawlerVerdicts, options => options.WithStrictOrdering());
    }

    /// <summary>
    /// A crawler's name and company are read from the reasons its verdict carries, by codes bound as
    /// values — the company from a confirmation alone, so a name nothing confirmed has none.
    /// </summary>
    [Fact]
    public void The_Crawler_List_Reads_A_Company_From_A_Confirmation_Alone()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteSourceCrawlersQuery(Window(), "example.com"));

        statement.Sql.Should().Contain(
            "signal_parameters[indexOf(signal_codes, {confirmed_code:String})]['operator']");
        statement.Sql.Should().Contain(
            "signal_parameters[indexOf(signal_codes, {declared_code:String})]['token']");
        statement.Sql.Should().NotContain("{declared_code:String})]['operator']");
        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "confirmed_code")
            .Which.Value.Should().Be("identity.confirmed_crawler");
        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "declared_code")
            .Which.Value.Should().Be("identity.declared_crawler");
    }

    /// <summary>
    /// "People" is a verdict, and one verdict: the visits the engine concluded were people, never
    /// a floor on the evidence or a wider set of conclusions, so the figures agree with the panel
    /// that shows the people as a category.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Keeps_Only_The_Visits_Judged_To_Be_People()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            Regex.Count(statement.Sql, "WHERE category = 'LikelyHuman'").Should().Be(1);
            statement.Sql.Should().Contain("FROM attributed");
        }
    }

    /// <summary>
    /// Each visit is reduced to its newest verdict before anything is kept, by the reduction the
    /// breakdown of who came uses — so a visit judged again is kept by the newer verdict and the
    /// people counted here are the people that panel counts.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Reduces_Each_Visit_To_Its_Newest_Verdict_First()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            statement.Sql.Should().Contain("argMax(category, (ruleset_major, ruleset_minor, classified_at))");
            statement.Sql.Should().Contain("GROUP BY session_key");
        }
    }

    /// <summary>
    /// A report is a person's report exactly when it falls inside a visit judged to be a person:
    /// between the first and last instants the verdict was reached from, and no further. A question
    /// that counts whole visits keeps the visit the verdict names — the one that began when it says —
    /// with the reports it had made by the verdict's last instant.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Keeps_A_Report_Only_Inside_Its_Verdict()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            statement.Sql.Should().Contain(
                statement.Sql.Contains("visited AS", StringComparison.Ordinal)
                    ? "AND visited.visit_started_at = people.began"
                    : "server_ts >= people.began");
            statement.Sql.Should().Contain("server_ts <= people.ended");
        }
    }

    /// <summary>
    /// A visit that began the evening before and ran into the window keeps the reports it made
    /// inside it, so the verdicts are read from as long before the window as a visit can be. A
    /// question that counts whole visits counts each in the window it began in, and reads the verdicts
    /// on those visits alone.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Reads_The_Verdicts_Its_Reports_Can_Fall_Under()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            statement.Sql.Should().Contain(
                statement.Sql.Contains("visited AS", StringComparison.Ordinal)
                    ? "AND started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')"
                    : "{from_ms:Int64} - {longest_visit_seconds:Int64} * 1000");
            statement.Parameters.Should().Contain(parameter =>
                parameter.Name == "longest_visit_seconds" && Equals(parameter.Value, 86400L));
        }
    }

    /// <summary>
    /// A verdict names a visit by the key the engine derived once both halves of the measurement
    /// were folded together, so the people are kept after identity is settled and never before — from
    /// the reports received or the visits begun, which put kept rows, settled when they were kept,
    /// beside the reports settled in the statement — except for presses, which only a browser can
    /// report and which carry the browser's key.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Narrows_After_Identity_Is_Settled()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            if (statement.Sql.Contains("pressed AS", StringComparison.Ordinal))
            {
                statement.Sql.Should().Contain("INNER JOIN people ON pressed.visitor_key = people.visitor_key");

                continue;
            }

            statement.Sql.IndexOf("attributed AS", StringComparison.Ordinal)
                .Should().BeGreaterThan(statement.Sql.IndexOf("identified AS", StringComparison.Ordinal));
            statement.Sql.Should().ContainAny(
                "ON received.visitor_key = people.visitor_key",
                "ON referred.visitor_key = people.visitor_key",
                "ON visited.visitor_key = people.visitor_key");
            statement.Sql.Should().Contain("FROM reconciled_events");
        }
    }

    /// <summary>
    /// The verdicts come from their own table, so keeping the people costs no second read of the
    /// activity: the reach back a day is over verdicts, never over reports.
    /// </summary>
    [Fact]
    public void Every_Question_Of_People_Still_Reads_Activity_Once()
    {
        foreach (var statement in EveryStatementAbout(Population.People))
        {
            ActivityRead().Matches(statement.Sql).Should().ContainSingle();
        }
    }

    /// <summary>
    /// The visits of people are the visits the engine judged: every visit is grouped from everybody's
    /// reports, exactly as the engine grouped it, and only then kept by the identity its verdict names,
    /// so nothing left out can merge two visits that were judged apart or split one that was judged
    /// whole.
    /// </summary>
    [Fact]
    public void The_Visits_Of_People_Are_The_Visits_Their_Verdicts_Name()
    {
        var people = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitShapeQuery(Window(), Visits()) { Population = Population.People }).Sql;
        var everybody = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits())).Sql;
        var grouped = everybody[..everybody.IndexOf("    reconstructed AS", StringComparison.Ordinal)];

        people.Should().StartWith(grouped.TrimEnd().TrimEnd(','));
        people.IndexOf("attributed AS", StringComparison.Ordinal)
            .Should().BeGreaterThan(people.IndexOf("visited AS", StringComparison.Ordinal));
        people.Should().Contain("FROM attributed\n        GROUP BY visitor_key, visit_started_at");
    }

    /// <summary>
    /// A population the compiler was not taught gets no statement at all, on the same terms as a
    /// question it was not taught: there is no default path that could improvise one.
    /// </summary>
    [Fact]
    public void A_Population_The_Compiler_Was_Not_Taught_Gets_No_Statement()
    {
        var act = () => AnalyticsSqlCompiler.Compile(
            Scope(),
            new OverviewQuery(Window()) { Population = (Population)7 });

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Visit_Journey()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Live_Visitors()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Live_Activity()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteLiveActivityQuery(HalfHour(), "example.com"));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Live_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteLivePagesQuery(HalfHour(), 10));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Live_Trail()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveTrail());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A trail is opened from a row on the reading of who is here, and the number of pages it shows
    /// has to be the number that row printed. That holds only while both count a page the same way:
    /// one page the visitor was on, gathered once however many reports described it. Two statements
    /// gathering by different things would disagree intermittently, on a screen, in front of the
    /// customer — so both group a visitor's activity by the path alone and neither knows anything
    /// about arrivals.
    /// </summary>
    [Fact]
    public void A_Trail_Counts_A_Page_The_Way_The_Row_It_Was_Opened_From_Counted_One()
    {
        var trail = AnalyticsSqlCompiler.Compile(Scope(), LiveTrail());

        trail.Sql.Should().Contain("GROUP BY path");
        trail.Sql.Should().NotContain("page_ordinal");
        trail.Sql.Should().NotContain("visit_ordinal");
    }

    /// <summary>
    /// The trail and the visit reconstruction open with the same ten columns in the same order, and
    /// one pair of helpers reads a step back from either. A change to one that left the other alone
    /// would not fail to compile; it would quietly read a press as an arrival.
    /// </summary>
    [Fact]
    public void A_Trail_Names_A_Step_The_Way_A_Finished_Visit_Names_One()
    {
        var trail = AnalyticsSqlCompiler.Compile(Scope(), LiveTrail());
        var journey = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        const string step = "at, press, path, status_code, engaged_ms, depth, label, control, target, target_kind";

        trail.Sql.Should().Contain(step);
        journey.Sql.Should().Contain(step);
    }

    /// <summary>
    /// A trail names one visitor and the name arrives from an address somebody typed. It is refused
    /// at the edge for being the wrong shape, and it reaches the store as a bound value regardless —
    /// so no spelling of it can become part of a statement.
    /// </summary>
    [Fact]
    public void A_Trail_Carries_Whose_It_Is_As_A_Value_Rather_Than_As_Text()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveTrail());

        statement.Sql.Should().NotContain(Visit.VisitorKey);
        statement.Sql.Should().Contain("WHERE visitor_key = {visitor_key:String}");
        statement.Parameters.Should().Contain(parameter =>
            parameter.Name == "visitor_key" && (string)parameter.Value == Visit.VisitorKey);
    }

    /// <summary>
    /// The address a visitor arrived from is the one personal value on an event, and the only
    /// reason any statement reads it is to settle whose crawlers an address belongs to before the
    /// engine is asked anything. Nothing about the present moment asks that question, and every one
    /// of these statements answers a screen — so an address must not travel with any of them. It is
    /// asserted rather than left to the reading of a column list, because the statement it would
    /// most naturally be copied from does select one.
    /// </summary>
    [Fact]
    public void No_Reading_About_Now_Asks_For_An_Address()
    {
        foreach (var statement in EveryReadingAboutNow())
        {
            statement.Sql.Should().NotContain("ip_address");
        }
    }

    /// <summary>
    /// A reading about the present moment is asked again every few seconds for as long as somebody
    /// is watching, so one that has become slow must give up rather than occupy the store until it
    /// finishes. The store's own default is no limit at all, and its setting for abandoning a query
    /// whose caller has gone away does not do it — so the limit is stated on every one of these
    /// statements, and this is what keeps it stated when a fourth is added.
    /// </summary>
    [Fact]
    public void Every_Reading_About_Now_Gives_Up_Rather_Than_Running_On()
    {
        foreach (var statement in EveryReadingAboutNow())
        {
            statement.Sql.Should().EndWith("SETTINGS max_execution_time = 10");
        }
    }

    /// <summary>
    /// Every other reconstruction of a visitor reaches a full day either side of its window, because
    /// a visit has to be read from where it began. These do not, and that is the decision that makes
    /// them cheap enough to ask on a beat: they describe a stretch of minutes rather than rebuilding
    /// anything, so a report outside the stretch is not part of the answer. A reach-back appearing
    /// here would be somebody assuming the shape of the statement beside it.
    /// </summary>
    [Fact]
    public void No_Reading_About_Now_Reaches_Outside_Its_Own_Minutes()
    {
        foreach (var statement in EveryReadingAboutNow())
        {
            statement.Sql.Should().NotContain("longest_visit_seconds");
            statement.Parameters.Should().NotContain(parameter => parameter.Name == "longest_visit_seconds");
        }
    }

    /// <summary>
    /// The two halves of the measurement are folded onto one key before anybody is counted. Without
    /// it a site reported by both its own server and the browser shows every visitor twice for the
    /// second or so before the browser echoes what it was given, which on a screen that renews
    /// itself is a number visibly disagreeing with itself.
    /// </summary>
    [Fact]
    public void Every_Reading_About_Now_Folds_The_Two_Halves_Together_First()
    {
        foreach (var statement in EveryReadingAboutNow())
        {
            statement.Sql.Should().Contain("identified AS");
        }
    }

    /// <summary>
    /// How busy a site is, and how much of that one answer had room for, are separate figures. A
    /// reading capped at a hundred visitors on a site holding three hundred has to say three
    /// hundred, or a sweep would be reported as exactly as busy as the list is long. How many of
    /// them each kind of site sent is counted beside it, over the same visitors and from the value
    /// each row's own kind is read back from — and there rather than beside the columns handed back,
    /// which carry every page each visitor was on and would be held in memory a second time.
    /// </summary>
    [Fact]
    public void A_Reading_Of_Who_Is_Here_Counts_Everybody_Before_It_Is_Cut_Short()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());
        var start = statement.Sql.IndexOf("gathered AS", StringComparison.Ordinal);
        var end = statement.Sql.IndexOf("GROUP BY visitor_key", start, StringComparison.Ordinal);
        var gathered = statement.Sql[start..end];
        var handedBack = statement.Sql[statement.Sql.LastIndexOf("\nSELECT\n", StringComparison.Ordinal)..];

        handedBack.Should().Contain("FROM gathered", "nothing may stand between the visitors and the list cut from them");
        gathered.Should().Contain("toUInt32(count() OVER ()) AS visitors_seen");

        foreach (var kind in new[] { "search", "assistant", "social", "link" })
        {
            gathered.Should().Contain($"toUInt32(countIf(from_kind = '{kind}') OVER ()) AS sent_by_{kind}");
            handedBack.Should().Contain($"sent_by_{kind}");
        }

        gathered.Should().NotContain("'direct'", "somebody nothing named a sender for is held as an empty text");
        handedBack.Should().NotContain("OVER (");
        statement.Sql.Should().Contain("LIMIT {limit:UInt32}");
        statement.Sql.IndexOf("visitors_seen", StringComparison.Ordinal)
            .Should().BeLessThan(statement.Sql.IndexOf("LIMIT {limit:UInt32}", StringComparison.Ordinal));
    }

    /// <summary>
    /// A reading covers a stretch of minutes rather than a visit, so somebody already on the site
    /// when it opened reaches it with no site having sent them, and a screen saying they came
    /// straight in would be saying something the window does not know. A visitor is seen arriving
    /// only where the window holds a page view of them, nothing of theirs comes before the earliest
    /// of those from any surface, and the page view that decides — the tracker's own ahead of any
    /// other surface's, since it reports where its page was reached from whenever the browser says,
    /// and the no-script image's behind every other, since it never says — does not name the site
    /// itself. A progress report, a departure or a press ahead of any page view is somebody already
    /// reading.
    /// </summary>
    [Fact]
    public void A_Visitor_Is_Seen_Arriving_Only_Where_The_Window_Holds_Their_Arrival()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());

        statement.Sql.Should().Contain("countIf(kind = 'PageView') > 0");
        statement.Sql.Should().Contain("AND min(server_ts) = minIf(server_ts, kind = 'PageView')");
        statement.Sql.Should().Contain("AND NOT argMinIf(");
        statement.Sql.Should().Contain("referrer_domain != '' AND sending_host = '',");
        statement.Sql.Should().Contain(
            "(surface != 'BrowserTracker', surface = 'NoScriptPixel', server_ts, event_id),");
        statement.Sql.Should().Contain("kind = 'PageView')) AS seen_arriving");
    }

    /// <summary>
    /// Where a visitor's pages were reached from is read to settle which site sent them and whether
    /// the window saw them arrive, and those two answers are all that is handed back. The address
    /// itself carries whatever the page that sent somebody put in it — a search somebody typed, a
    /// token in a link — and a screen of who is here has no use for any of it. Asserted on the
    /// selection the reader takes its columns from, because every expression above it has to read
    /// the referrer to answer anything at all.
    /// </summary>
    [Fact]
    public void A_Reading_Of_Who_Is_Here_Hands_Back_No_Referring_Address()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());
        var tail = statement.Sql[statement.Sql.LastIndexOf("\nSELECT\n", StringComparison.Ordinal)..];

        tail.Should().NotContain("source_address");
        tail.Should().NotContain("referrer_domain");
    }

    /// <summary>
    /// A drawing of the last half hour has a column for every minute in it, including the minutes
    /// nothing happened in. The store answers only about minutes that produced a row, and a drawing
    /// built from those alone closes the gaps up and shows a busy half hour where there was a quiet
    /// one — so the filling is the statement's job, where the window is known.
    /// </summary>
    [Fact]
    public void A_Reading_Of_The_Last_Half_Hour_Leaves_No_Minute_Out()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteLiveActivityQuery(HalfHour(), "example.com"));

        statement.Sql.Should().Contain("ORDER BY minute WITH FILL");
        statement.Sql.Should().Contain("STEP INTERVAL 1 MINUTE");
    }

    /// <summary>
    /// The page beside a visitor's row and the page they are counted under in the list of pages
    /// being read are the same page, because both statements place a visitor by the same
    /// expression over the same population. A visitor printed beside one page and counted under
    /// another would be the four panels of the screen disagreeing in front of the customer.
    /// </summary>
    [Fact]
    public void The_Pages_Being_Read_Place_Each_Visitor_Where_The_Row_Listing_Them_Does()
    {
        var rows = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SiteLivePagesQuery(HalfHour(), 10));

        foreach (var statement in new[] { rows, pages })
        {
            statement.Sql.Should().Contain("argMax(path, (server_ts, event_id)) AS current_path");
            statement.Sql.Should().Contain("GROUP BY visitor_key");
            statement.Sql.Should().Contain("WHERE visitor_key != ''");
        }
    }

    /// <summary>
    /// A page left on a screen reports for as long as it stays there, and once the day changes its
    /// reports arrive under a key no visit is ever made of. Somebody is here only while the window
    /// holds a page they opened — decided of the visitor, before anybody is counted or placed, and
    /// on the same terms in the list of who is here and the pages they are on, or the two would
    /// disagree by one for every page left open.
    /// </summary>
    [Fact]
    public void Somebody_Is_Here_Only_While_The_Window_Holds_A_Page_They_Opened()
    {
        var rows = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SiteLivePagesQuery(HalfHour(), 10));

        foreach (var statement in new[] { rows, pages })
        {
            var start = statement.Sql.IndexOf("gathered AS", StringComparison.Ordinal);
            var end = statement.Sql.IndexOf("FROM gathered", StringComparison.Ordinal);
            var gathered = statement.Sql[start..end];

            gathered.Should().Contain("GROUP BY visitor_key");
            gathered.Should().Contain("HAVING countIf(kind = 'PageView') > 0");
        }
    }

    /// <summary>
    /// Each visitor stands on one page and the pages count visitors, so across every page they add
    /// up to the visitors seen. Counting deliveries, or keeping a page only where something was
    /// delivered, would break the sum in a way no test of the figures alone would catch.
    /// </summary>
    [Fact]
    public void The_Pages_Being_Read_Add_Up_To_The_Visitors_Seen()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteLivePagesQuery(HalfHour(), 10));
        var counted = statement.Sql[statement.Sql.IndexOf("FROM gathered", StringComparison.Ordinal)..];

        counted.Should().Contain("GROUP BY path");
        counted.Should().Contain("ORDER BY visitors DESC, path");
        counted.Should().NotContain("HAVING");
        statement.Sql.Should().Contain("toInt64(count()) AS visitors");
        statement.Sql.Should().NotContain("page_views");
        statement.Sql.Should().NotContain("uniqExact");
    }

    /// <summary>
    /// A page both halves of the measurement saw is opened, in the live reading, by the sighting a
    /// finished visit opens it with: the request path's, which is the one that knows what the site
    /// answered. A rule that turns on whether a page was served then reaches the same conclusion
    /// about a visitor while they are here as once they have gone.
    /// </summary>
    [Fact]
    public void A_Live_Reading_Opens_A_Page_With_The_Sighting_A_Finished_Visit_Opens_It_With()
    {
        var rows = AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors());
        var journey = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        // The request path's sighting sorts first because the browser test sorts false before true.
        rows.Sql.Should().Contain(
            "ORDER BY surface IN ('BrowserTracker', 'NoScriptPixel'), kind != 'PageView', server_ts, event_id) = 1 AS opens_page");
        journey.Sql.Should().Contain(
            "ORDER BY is_second_sighting, kind != 'PageView', server_ts, event_id) = 1 AS opens_page");
    }

    /// <summary>
    /// A question the compiler has not been taught produces no statement rather than a partial one,
    /// and adding a group of them must not turn that into a statement that happens to compile.
    /// </summary>
    [Fact]
    public void A_Reading_Refuses_A_Limit_Beyond_What_One_Answer_Carries()
    {
        var beyondTheCap = () => new SiteLiveVisitorsQuery(
            HalfHour(),
            "example.com",
            SiteLiveVisitorsQuery.MostVisitors + 1);

        var beyondTheTrail = () => new SiteLiveTrailQuery(
            HalfHour(),
            Visit.VisitorKey,
            SiteLiveTrailQuery.MostSteps + 1);

        beyondTheCap.Should().Throw<ArgumentOutOfRangeException>();
        beyondTheTrail.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Traffic_Breakdown()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new TrafficBreakdownQuery(Window()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Ai_Crawler_Visits()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new AiCrawlerVisitsQuery(Window()));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Traffic_Series_By_Day()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Day));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Traffic_Series_By_Hour()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Hour));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Traffic_Series_By_Week()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Week));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Traffic_Series_By_Month()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Month));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// Every bucket a series hands back is cut where the website is, and so is every bucket its
    /// fill invents: both ends of the fill are named by the expression that names the counted
    /// buckets, so a bucket nothing happened in is one the store could have counted something in.
    /// Named any other way, an empty week would be drawn at a different hour from the weeks either
    /// side of it, or beside a second copy of one of them.
    /// </summary>
    [Fact]
    public void Every_Bucket_Is_Cut_And_Filled_Where_The_Website_Is()
    {
        foreach (var granularity in Enum.GetValues<TimeGranularity>())
        {
            foreach (var (statement, cutFrom) in SeriesCutInto(granularity))
            {
                var counted = CalendarBucket().Match(statement.Sql);
                var fill = Fill().Match(statement.Sql);

                counted.Success.Should().BeTrue("{0} buckets are counted", granularity);
                fill.Success.Should().BeTrue("{0} buckets are filled", granularity);

                var cut = counted.Groups["cut"].Value;

                cut.Should().Contain(cutFrom).And.Contain("{time_zone:String}");
                fill.Groups["first"].Value.Should().Be(cut.Replace(cutFrom, WindowOpens, StringComparison.Ordinal));
                fill.Groups["last"].Value.Should().Be(cut.Replace(cutFrom, WindowLastInstant, StringComparison.Ordinal));
                statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "time_zone")
                    .Which.Value.Should().Be("Europe/London");
            }
        }
    }

    /// <summary>
    /// A week runs Monday to Sunday, as ISO 8601 has it, and is found from the date where the
    /// website is rather than the date in UTC — which in Kolkata is still Sunday for the first five
    /// and a half hours of Monday.
    /// </summary>
    [Fact]
    public void A_Week_Begins_On_A_Monday()
    {
        foreach (var (statement, cutFrom) in SeriesCutInto(TimeGranularity.Week))
        {
            statement.Sql.Should().Contain($"toMonday(toDate({cutFrom}, {{time_zone:String}}))");
            statement.Sql.Should().NotContain("toStartOfWeek(");
        }
    }

    /// <summary>
    /// A series fills its buckets by the names the website's calendar gives them — a day, a week
    /// or a month by the local date it begins on — and puts each at the instant it begins only once
    /// the fill is done, outside it, by the one conversion counted and invented buckets share.
    /// Filled as instants instead, a day whose midnight the clocks skip would step every bucket
    /// after it an hour away from where the store begins a counted one, and each later day would
    /// come back twice.
    /// </summary>
    /// <remarks>
    /// What a bucket is named by is pinned exactly, because a name that is already an instant would
    /// pass every other assertion here: a conversion of an instant to an instant changes nothing,
    /// and the fill would step instants again.
    /// </remarks>
    /// <param name="granularity">How wide each bucket is.</param>
    /// <param name="named">
    /// What a bucket is named by before it is filled, with <c>{cutFrom}</c> standing for the instant
    /// it is cut from: a local date for a day, a week or a month, and the top of an hour for an hour.
    /// </param>
    /// <param name="beginning">The instant a bucket is put at, as the statement writes it.</param>
    [Theory]
    [InlineData(TimeGranularity.Hour, "toStartOfHour({cutFrom}, {time_zone:String})", "calendar_bucket")]
    [InlineData(
        TimeGranularity.Day,
        "toDate({cutFrom}, {time_zone:String})",
        "toDateTime(calendar_bucket, {time_zone:String})")]
    [InlineData(
        TimeGranularity.Week,
        "toMonday(toDate({cutFrom}, {time_zone:String}))",
        "toDateTime(calendar_bucket, {time_zone:String})")]
    [InlineData(
        TimeGranularity.Month,
        "toStartOfMonth(toDate({cutFrom}, {time_zone:String}))",
        "toDateTime(calendar_bucket, {time_zone:String})")]
    public void A_Bucket_Is_Put_At_The_Instant_It_Begins_Only_Once_It_Is_Filled(
        TimeGranularity granularity,
        string named,
        string beginning)
    {
        foreach (var (statement, cutFrom) in SeriesCutInto(granularity))
        {
            var fill = Fill().Match(statement.Sql);
            var filledBy = fill.Groups["order"].Value;

            CalendarBucket().Match(statement.Sql).Groups["cut"].Value
                .Should().Be(named.Replace("{cutFrom}", cutFrom, StringComparison.Ordinal));
            filledBy.Should().EndWith("calendar_bucket");
            fill.Groups["then"].Value.Should().Be(filledBy.Replace("calendar_bucket", "bucket", StringComparison.Ordinal));
            NamedBucket().Match(statement.Sql).Groups["beginning"].Value.Should().Be(beginning);
        }
    }

    /// <summary>
    /// The fill steps by one bucket of the calendar rather than by a number of seconds, and reaches
    /// past its last bucket by the same step — so a month of any length steps to the first of the
    /// next one, and a day or a week across a change of the clocks to the next local date.
    /// </summary>
    [Fact]
    public void A_Fill_Steps_By_The_Calendar()
    {
        foreach (var granularity in Enum.GetValues<TimeGranularity>())
        {
            var oneBucket = $"INTERVAL 1 {granularity.ToString().ToUpperInvariant()}";

            foreach (var (statement, _) in SeriesCutInto(granularity))
            {
                var fill = Fill().Match(statement.Sql);

                fill.Groups["step"].Value.Should().Be(oneBucket);
                fill.Groups["reach"].Value.Should().Be(oneBucket);
            }
        }
    }

    /// <summary>
    /// A bucket size the compiler was not taught gets no statement, on the same terms as a question
    /// it was not taught: there is no default it could fall back on that would still be a calendar.
    /// </summary>
    [Fact]
    public void A_Bucket_Size_The_Compiler_Was_Not_Taught_Gets_No_Statement()
    {
        const TimeGranularity untaught = (TimeGranularity)7;

        var series = () => Compile(untaught, TimeSeriesMetric.PageViews);
        var post = () => AnalyticsSqlCompiler.Compile(Scope(), PostSeries(untaught, Population.Everybody));
        var traffic = () => AnalyticsSqlCompiler.Compile(Scope(), new TrafficSeriesQuery(Window(), untaught));

        series.Should().Throw<ArgumentOutOfRangeException>();
        post.Should().Throw<ArgumentOutOfRangeException>();
        traffic.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Judged_Sessions()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(50, 100));

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Judged_Sessions_By_Detail()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Site_Visit_Details()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Facets());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A filter never offers something the list beneath it cannot show, so only visits that have
    /// been judged offer a value. Only those the rebuild could still describe, too: a visit whose
    /// activity has aged out has no details left, and offering it as "nothing established" would be
    /// a claim about the visitor rather than about the store.
    /// </summary>
    [Fact]
    public void A_Detail_Is_Offered_Only_From_Visits_That_Were_Judged()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Facets());

        statement.Sql.Should().Contain("WHERE session_key IN (SELECT session_key FROM judged)");
    }

    /// <summary>
    /// A busy site's pages run into thousands and a list nobody can reach the bottom of is not a
    /// choice, so each detail keeps its commonest values and stops there.
    /// </summary>
    [Fact]
    public void Each_Detail_Offers_Only_Its_Commonest_Values()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Facets());

        statement.Sql.Should().Contain("ORDER BY kind, visits DESC, value");
        statement.Sql.Should().Contain("LIMIT {most_values:UInt32} BY kind");
    }

    /// <summary>
    /// The store writes a common table expression out again wherever it is named, so nine
    /// selections laid end to end would rebuild every visit in the period nine times over. The nine
    /// details are unfolded from one array instead, over a single pass, and the rebuild is named
    /// once.
    /// </summary>
    [Fact]
    public void Every_Detail_Is_Counted_In_One_Pass_Over_The_Rebuild()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Facets());

        statement.Sql.Should().Contain("arrayJoin([");
        statement.Sql.Split("FROM described").Should().HaveCount(2);
    }

    /// <summary>
    /// Every detail a reader can narrow to is one the panel can offer them. The two statements name
    /// the nine independently — one as a condition, the other as a value it reports — and a detail
    /// present in one and absent from the other is either a filter with nothing to offer or an
    /// option that narrows nothing.
    /// </summary>
    [Fact]
    public void Every_Detail_A_Reader_Can_Narrow_To_Is_One_The_Answer_Offers()
    {
        var offered = AnalyticsSqlCompiler.Compile(Scope(), Facets());
        var narrowed = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        var details = OfferedDetail().Matches(offered.Sql)
            .Select(match => match.Groups[1].Value)
            .ToArray();

        details.Should().HaveCount(9);

        foreach (var detail in details)
        {
            narrowed.Sql.Should().Contain($"OR {detail} IN ");
        }
    }

    /// <summary>
    /// A detail is offered under the address of the site that sent the visits, and a measured site
    /// is never one of its own sources — so a question that arrived without the site's own address
    /// would offer a reader their own site as somewhere their readers came from.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Describing_A_Period_Without_The_Site_Own_Address_Is_Refused(string domain)
    {
        var act = () => new SiteVisitFacetsQuery(Window(), IdleTimeout, domain);

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// The count describes the whole window rather than the slice returned, so a list can say how
    /// far through it somebody is and stop when there is genuinely nothing left. Counted from the
    /// rows returned instead, a period would be reported as holding whatever a screenful happens
    /// to be, and the list would stop without admitting there is more behind it.
    /// </summary>
    [Fact]
    public void The_Visit_List_Counts_The_Whole_Window_Rather_Than_The_Slice()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10, 20));

        statement.Sql.Should().Contain("count() OVER ()");
    }

    /// <summary>
    /// Two visits beginning in the same millisecond are ordinary on a busy site. Without the visit's
    /// own key breaking the tie they could swap places between one slice and the next, and one of
    /// them would be shown twice while the other was never seen at all.
    /// </summary>
    [Fact]
    public void The_Visit_List_Is_Ordered_Totally_So_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10, 20));

        statement.Sql.Should().Contain("ORDER BY started_at DESC, session_key");
    }

    [Fact]
    public void Starting_The_Visit_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new JudgedSessionsQuery(Window(), IdleTimeout, "example.com", 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// What the reader narrowed to is bound like every other value, so a list of conclusions never
    /// reaches the statement as text.
    /// </summary>
    [Fact]
    public void Narrowing_The_Visit_List_Binds_What_Was_Asked_For()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing
            {
                Categories = [TrafficCategory.LikelyHuman, TrafficCategory.KnownAiCrawler],
                LeastStrength = EvidenceStrength.Moderate,
                LeastPages = 1,
            }));

        statement.Sql.Should().NotContain("LikelyHuman").And.NotContain("Moderate");

        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "categories")
            .Which.Value.Should().BeEquivalentTo(NarrowedCategories);

        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "least_pages")
            .Which.Value.Should().Be(1U);
    }

    /// <summary>
    /// A floor on the evidence means every band at or above it, written out as the set the store
    /// spells them by rather than compared as a number the store happens to have recorded.
    /// </summary>
    [Fact]
    public void Asking_For_Strong_Evidence_Includes_Everything_Above_It()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing { LeastStrength = EvidenceStrength.Strong }));

        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "strengths")
            .Which.Value.Should().BeEquivalentTo(StrongEvidenceAndAbove);
    }

    /// <summary>
    /// Nothing asked for is every visit, and the statement says so rather than being assembled a
    /// second way: one shape of statement is one plan for the store and one text to approve.
    /// </summary>
    [Fact]
    public void Narrowing_By_Nothing_Leaves_The_Statement_Unchanged()
    {
        var narrowed = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing { Categories = [TrafficCategory.LikelyHuman] }));

        var whole = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        whole.Sql.Should().Be(narrowed.Sql);

        whole.Parameters.Should().ContainSingle(parameter => parameter.Name == "categories")
            .Which.Value.Should().BeEquivalentTo(Array.Empty<string>());
    }

    /// <summary>
    /// A visit is kept or dropped on the verdict a reader would be shown. Narrowing before the
    /// reduction to one row per visit would find a visit by a conclusion newer rules have already
    /// replaced.
    /// </summary>
    [Fact]
    public void Narrowing_Happens_After_Each_Visit_Is_Reduced_To_One_Verdict()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing { Categories = [TrafficCategory.LikelyHuman] }));

        statement.Sql.IndexOf("LIMIT 1 BY session_key", StringComparison.Ordinal).Should()
            .BeLessThan(statement.Sql.IndexOf("toString(category) IN", StringComparison.Ordinal));
    }

    /// <summary>
    /// A narrowing that asks what a visit itself was cannot be answered from the verdicts, so the
    /// period's visits are rebuilt from activity and joined on the identity the engine derived.
    /// Reading a stored copy instead would freeze both catalogues at the moment each visit was
    /// judged, and leave the same visit filed one way on a card and another way in this list.
    /// </summary>
    [Theory]
    [InlineData("server_ts >= fromUnixTimestamp64Milli({from_ms:Int64} - {longest_visit_seconds:Int64} * 1000, 'UTC')")]
    [InlineData("INNER JOIN narrowed USING (session_key)")]
    public void Narrowing_The_Visit_List_By_What_A_Visit_Was_Rebuilds_The_Period(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        statement.Sql.Should().Contain(expected);
    }

    /// <summary>
    /// Every row says what its visit was, so the ordinary list rebuilds too — but only the visits
    /// on the page it is showing. The slice of verdicts is taken first and the activity read is
    /// bounded by that slice's own span, never by the period: a page of twenty-five visits costs
    /// about two days of activity however long the period is.
    /// </summary>
    [Fact]
    public void The_Ordinary_List_Rebuilds_The_Page_It_Shows_And_Not_The_Period()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        statement.Sql.Should().Contain("described AS");
        statement.Sql.Should().Contain("(SELECT earliest_ms FROM span) - {longest_visit_seconds:Int64} * 1000");
        statement.Sql.Should().Contain("(SELECT latest_ms FROM span) + {longest_visit_seconds:Int64} * 1000");
        statement.Sql.Should().NotContain("{from_ms:Int64} - {longest_visit_seconds:Int64}");
        statement.Sql.Should().NotContain("{to_ms:Int64} + {longest_visit_seconds:Int64}");
    }

    /// <summary>
    /// The page's span is settled from the verdicts on it before any activity is read, and the
    /// read reaches a day either side of that span — as long as a visit can be — so every visit on
    /// the page is read whole. The reach is bound, never written in.
    /// </summary>
    [Fact]
    public void The_Page_Is_Read_A_Day_Either_Side_Of_The_Visits_On_It()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        statement.Sql.Should().Contain("toUnixTimestamp64Milli(min(started_at)) AS earliest_ms");
        statement.Sql.Should().Contain("toUnixTimestamp64Milli(max(ended_at)) AS latest_ms");
        statement.Parameters.Should().Contain(parameter =>
            parameter.Name == "longest_visit_seconds" && (long)parameter.Value == 86400);
    }

    /// <summary>
    /// The rebuild names two catalogues and what counts as one visit, and the ordinary list
    /// carries the rebuild, so it binds all of them. A statement naming a placeholder nothing is
    /// bound to is refused by the store outright.
    /// </summary>
    [Fact]
    public void The_Ordinary_List_Binds_The_Catalogues_It_Names()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        statement.Parameters.Select(parameter => parameter.Name).Should()
            .Contain(["site_domain", "source_keys", "hosting_numbers", "idle_seconds", "longest_visit_seconds"]);
    }

    /// <summary>
    /// The store writes a common table expression out again wherever it is named, so a period
    /// rebuilt for narrowing and rebuilt a second time for describing would cost two rebuilds. The
    /// narrowed list writes the rebuild once and joins the verdicts to it, so the rows are
    /// described from the same rebuild that kept them.
    /// </summary>
    [Fact]
    public void A_Narrowed_List_Rebuilds_The_Period_Once_And_Describes_Its_Rows_From_That_Rebuild()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        ActivityRead().Matches(statement.Sql).Should().ContainSingle();
        statement.Sql.Should().NotContain("FROM span");
        statement.Sql.Should().Contain("INNER JOIN narrowed USING (session_key)");
    }

    /// <summary>
    /// The page is named once by the rows and once by each end of its span, but the rebuild of the
    /// activity behind it is written once. Verdicts are a bounded, indexed read; a rebuild is not.
    /// </summary>
    [Fact]
    public void The_Ordinary_List_Writes_One_Rebuild_Too()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        ActivityRead().Matches(statement.Sql).Should().ContainSingle();
    }

    /// <summary>
    /// A visit whose activity has aged out of the store is still a visit that was judged, and the
    /// list shows it, saying nothing about itself — which is what the panel opened from it says
    /// too. Dropping it would make the count at the foot of the list disagree with the rows.
    /// </summary>
    [Fact]
    public void Every_Listed_Visit_Is_Listed_Whether_Or_Not_Its_Activity_Remains()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Judged(10));

        statement.Sql.Should().Contain("LEFT JOIN described USING (session_key)");
    }

    /// <summary>
    /// A row and the panel opened from it describe one visit, so both shapes of the list settle
    /// each of the eight facts with the expression the opened visit settles it with, and hand them
    /// back in the order the opened visit does. Two expressions for one fact would eventually name
    /// a different browser on the row and under it.
    /// </summary>
    [Fact]
    public void A_Listed_Visit_Is_Described_On_The_Same_Terms_As_The_Visit_Opened_From_It()
    {
        var journey = new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200);

        CompiledStatement[] statements =
        [
            AnalyticsSqlCompiler.Compile(Scope(), Judged(10)),
            AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail()),
            AnalyticsSqlCompiler.Compile(Scope(), journey),
        ];

        foreach (var statement in statements)
        {
            foreach (var expression in ContextExpressions)
            {
                statement.Sql.Should().Contain(expression);
            }

            var tail = statement.Sql[statement.Sql.LastIndexOf("\nSELECT\n", StringComparison.Ordinal)..];
            var positions = ContextColumns.Select(column => tail.IndexOf(column, StringComparison.Ordinal)).ToArray();

            positions.Should().OnlyContain(position => position >= 0);
            positions.Should().BeInAscendingOrder();
        }
    }

    /// <summary>
    /// A listed visit names the page it landed on with the value the list keeps a visit by when a
    /// reader narrows to the visits that landed on a page: the first page the rebuild settles for
    /// the visit, read from the one column both use. A row naming one page beneath a filter that
    /// kept it for another would show somebody a visit under a heading it does not match. The page
    /// follows the eight facts rather than joining them, so the account the opened visit gives stays
    /// the eight it is.
    /// </summary>
    [Fact]
    public void A_Listed_Visit_Names_The_Page_It_Landed_On_From_The_Column_The_Landed_On_Narrowing_Reads()
    {
        var narrowed = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        narrowed.Sql.Should().Contain("OR entry_path IN {entry_pages:Array(String)}");

        foreach (var statement in new[] { AnalyticsSqlCompiler.Compile(Scope(), Judged(10)), narrowed })
        {
            statement.Sql.Should().Contain("argMinIf(path, (server_ts, event_id), opens_page) AS entry_path");

            var tail = statement.Sql[statement.Sql.LastIndexOf("\nSELECT\n", StringComparison.Ordinal)..];

            tail.Should().Contain("    system_name,\n    entry_path\nFROM");
        }
    }

    /// <summary>
    /// One shape whatever combination was named, on the same terms as the narrowing the verdicts
    /// answer: an empty set is the question "all of them", so the store gets one plan to reuse and
    /// there is one statement to read rather than one per combination somebody might ask for.
    /// </summary>
    [Fact]
    public void Narrowing_By_Any_Combination_Of_Details_Leaves_The_Statement_Unchanged()
    {
        var one = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing { Countries = ["IN"] }));

        var everything = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing
            {
                Categories = [TrafficCategory.LikelyHuman],
                LeastStrength = EvidenceStrength.Strong,
                LeastPages = 2,
                Devices = [DeviceClass.Phone],
                SourceKinds = [SourceChannel.Search],
                Browsers = ["Firefox"],
                OperatingSystems = ["Android"],
                Countries = ["IN"],
                Towns = ["Jaipur"],
                Networks = ["Hetzner Online"],
                Sources = ["Google"],
                EntryPages = ["/pricing"],
            }));

        everything.Sql.Should().Be(one.Sql);
    }

    /// <summary>
    /// What nothing established is held as an empty text rather than as the word the vocabulary
    /// spells it by, because that is what the rebuild produces where no report said anything at
    /// all. So asking to see the visits nobody could place has to ask for the empty text, and the
    /// two closed sets are the only narrowings where that mapping has to be performed.
    /// </summary>
    [Theory]
    [InlineData("devices")]
    [InlineData("source_kinds")]
    public void Asking_For_The_Visits_Nothing_Was_Established_About_Asks_For_An_Empty_Value(string bound)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing
            {
                Devices = [DeviceClass.Unknown],
                SourceKinds = [SourceChannel.Direct],
            }));

        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == bound)
            .Which.Value.Should().BeEquivalentTo(NothingEstablished);
    }

    /// <summary>
    /// A visit is still kept or dropped on the verdict a reader would be shown, and the count still
    /// describes the narrowed list — so the verdicts are reduced to one per visit before they are
    /// joined to the narrowed rebuild, and the count is taken over what the join kept.
    /// </summary>
    [Fact]
    public void Narrowing_By_What_A_Visit_Was_Still_Counts_The_Narrowed_List()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        statement.Sql.IndexOf("LIMIT 1 BY session_key", StringComparison.Ordinal).Should()
            .BeLessThan(statement.Sql.IndexOf("INNER JOIN narrowed", StringComparison.Ordinal));

        statement.Sql.Should().Contain("count() OVER ()");
    }

    /// <summary>
    /// A narrowing may ask which site sent a visit, and the measured site is never one of its own
    /// sources — so the statement needs the site's own address, and a question that arrived without
    /// one would quietly report a site as its own busiest source.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_Visit_List_Without_The_Site_Own_Address_Is_Refused(string domain)
    {
        var act = () => new JudgedSessionsQuery(Window(), IdleTimeout, domain, 10);

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verdicts are kept per ruleset, so a visit judged under two of them exists twice. Both
    /// statements reduce to the newest ruleset that has an opinion about a visit; without that,
    /// improving the rules would double every number on the screen and count one visit as both a
    /// person and a crawler.
    /// </summary>
    [Theory]
    [InlineData("ruleset_major, ruleset_minor, classified_at")]
    [InlineData("session_key")]
    public void The_Breakdown_Counts_Each_Visit_Once(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new TrafficBreakdownQuery(Window()));

        statement.Sql.Should().Contain(expected);
    }

    /// <summary>
    /// The series reduces each visit to one verdict on exactly the terms the breakdown does, and
    /// takes the instant it buckets on from that same row. A visit dated by one ruleset and counted
    /// by another would drift between the two answers without either of them being wrong.
    /// </summary>
    [Theory]
    [InlineData("argMax(started_at, (ruleset_major, ruleset_minor, classified_at))")]
    [InlineData("GROUP BY session_key")]
    public void The_Series_Counts_Each_Visit_Once(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Day));

        statement.Sql.Should().Contain(expected);
    }

    /// <summary>
    /// Every category the window held covers the whole of it, because the fill restarts inside each
    /// one. Ordered the other way round the answer comes back ragged — a category's counts as long
    /// as its own busiest run rather than as long as the bucket list — and a reader lining the two
    /// up against each other would read every count against the wrong day.
    /// </summary>
    [Fact]
    public void Every_Category_In_The_Series_Covers_The_Whole_Window()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), TimeGranularity.Hour));

        statement.Sql.Should().Contain("ORDER BY category, bucket");
        statement.Sql.Should().Contain("WITH FILL");
        statement.Sql.Should().Contain("STEP INTERVAL 1 HOUR");
    }

    /// <summary>
    /// How finely to cut a period is the only thing a caller chooses about this statement, and
    /// their word for it never reaches the text: it is looked up in a closed set on the way in and
    /// the statement is assembled from identifiers this codebase owns. What the caller does supply
    /// — the site and both ends of the window — is bound rather than written in.
    /// </summary>
    [Theory]
    [InlineData(TimeGranularity.Day, "toDate(argMax(started_at")]
    [InlineData(TimeGranularity.Hour, "toStartOfHour(argMax(started_at")]
    public void A_Series_Names_The_Site_And_The_Window_Rather_Than_Writing_Them_In(
        TimeGranularity granularity,
        string bucket)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TrafficSeriesQuery(Window(), granularity));

        statement.Sql.Should().Contain(bucket);
        statement.Sql.Should().NotContain(SiteId.ToString());
        statement.Sql.Should().NotContain(From.ToUnixTimeMilliseconds().ToString(null as IFormatProvider));
        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "time_zone");
    }

    /// <summary>
    /// How much evidence stood behind a conclusion is reported beside it rather than folded into
    /// it. A hundred visits called a crawler on weak evidence is a different statement from a
    /// hundred called one on strong evidence, and collapsing them would hide the distinction the
    /// product exists to make.
    /// </summary>
    [Fact]
    public void The_Breakdown_Reports_Strength_Alongside_Category()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new TrafficBreakdownQuery(Window()));

        statement.Sql.Should().Contain("GROUP BY category, strength");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(JudgedSessionsQuery.MostSessions + 1)]
    public void Asking_For_An_Impossible_Number_Of_Visits_Is_Refused(int limit)
    {
        var act = () => new JudgedSessionsQuery(Window(), IdleTimeout, "example.com", limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SitePagesQuery.MostPages + 1)]
    public void Asking_For_An_Impossible_Number_Of_Pages_Is_Refused(int limit)
    {
        var act = () => new SitePagesQuery(Window(), limit);
        var every = () => new AllPagesQuery(To, PagesLiveFrom, [], limit, 0);

        act.Should().Throw<ArgumentOutOfRangeException>();
        every.Should().Throw<ArgumentOutOfRangeException>();
        AllPagesQuery.MostPages.Should().Be(SitePagesQuery.MostPages);
    }

    [Fact]
    public void Starting_The_Page_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SitePagesQuery(Window(), 10, -1);
        var every = () => new AllPagesQuery(To, PagesLiveFrom, [], 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
        every.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Every page is listed for words, or for none — never for words that are missing or empty, nor for more
    /// than a search can hold — and from a month that has begun.
    /// </summary>
    [Fact]
    public void Asking_For_Every_Page_By_Words_No_Search_Holds_Or_From_A_Month_Not_Begun_Is_Refused()
    {
        ImmutableArray<string> tooMany = [.. Enumerable.Range(0, AllPagesQuery.MostWords + 1).Select(word => $"w{word}")];
        Func<AnalyticsQuery>[] unworded =
        [
            () => new AllPagesQuery(To, PagesLiveFrom, default, 10, 0),
            () => new AllPagesQuery(To, PagesLiveFrom, ["guide", ""], 10, 0),
        ];
        Func<AnalyticsQuery>[] overreaching =
        [
            () => new AllPagesQuery(To, PagesLiveFrom, tooMany, 10, 0),
            () => new AllPagesQuery(From.AddTicks(-1), PagesLiveFrom, [], 10, 0),
        ];
        var unmonthed = () => new AllPagesQuery(To, null!, [], 10, 0);

        foreach (var ask in unworded)
        {
            ask.Should().ThrowExactly<ArgumentException>();
        }

        foreach (var ask in overreaching)
        {
            ask.Should().ThrowExactly<ArgumentOutOfRangeException>();
        }

        unmonthed.Should().ThrowExactly<ArgumentNullException>();
        new AllPagesQuery(From, PagesLiveFrom, [], 10, 0).LiveFrom.Should().Be(From);
    }

    /// <summary>
    /// Each figure describes the whole window rather than the slice returned, so it stays still
    /// while somebody moves through the list. Worked out from the rows returned instead, the
    /// busiest page of a large site would be reported at several times the share it has, and
    /// every slice would begin with a full-length bar.
    /// </summary>
    [Theory]
    [InlineData("sum(page_views) OVER ()")]
    [InlineData("count() OVER ()")]
    [InlineData("max(page_views) OVER ()")]
    public void The_Page_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(Window(), 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    /// <summary>
    /// Two addresses with equal traffic could otherwise swap places between one slice and the
    /// next, which would show one of them twice and never show the other at all.
    /// </summary>
    [Fact]
    public void The_Page_List_Orders_Totally_So_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(Window(), 10, 40));

        statement.Sql.Should().Contain("ORDER BY page_views DESC, path");
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "limit", "offset", "kept_before_ms", "kept_days", "kept_generations");
    }

    /// <summary>
    /// The list and the headline are the same arithmetic, so a share taken against one is a share
    /// of the other. Counting reports here while the headline counts deliveries would put a page
    /// on the list at twice the traffic the site is told it had.
    /// </summary>
    [Theory]
    [InlineData("greatest(")]
    [InlineData("countIf(kind = 'PageView' AND surface IN ('BrowserTracker', 'NoScriptPixel'))")]
    [InlineData("countIf(kind = 'PageView' AND surface NOT IN ('BrowserTracker', 'NoScriptPixel'))")]
    [InlineData("if(visitor_key = '', countIf(kind = 'PageView'), delivered) AS page_views")]
    public void The_Page_List_Counts_Deliveries_On_The_Same_Terms_As_The_Headline(string arithmetic)
    {
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(Window(), 10));
        var overview = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));

        pages.Sql.Should().Contain(arithmetic);
        overview.Sql.Should().Contain(arithmetic);
    }

    /// <summary>
    /// A page named only by reports about it being read is a page whose arrival was announced under
    /// another key — the network changed, or the day did — so counting it here counts the same
    /// delivery a second time, under a second visitor.
    /// </summary>
    [Fact]
    public void A_Page_Only_Ever_Reported_As_Read_Is_Not_A_Second_Delivery()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));

        statement.Sql.Should().NotContain("kind != 'PageView'");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SiteLocationsQuery.MostPlaces + 1)]
    public void Asking_For_An_Impossible_Number_Of_Places_Is_Refused(int limit)
    {
        var act = () => new SiteLocationsQuery(Window(), LocationGrouping.Country, limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Starting_The_Place_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SiteLocationsQuery(Window(), LocationGrouping.Country, 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// The same rule the page list follows, for the same reason: a share taken against the rows
    /// on screen would report the busiest country of a widely-read site at several times the
    /// share it has, and a bar drawn against whatever led one slice would start every slice full.
    /// </summary>
    [Theory]
    [InlineData("sum(visitors) OVER ()")]
    [InlineData("count() OVER ()")]
    [InlineData("max(visitors) OVER ()")]
    public void The_Place_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Country, 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    /// <summary>
    /// Two towns of the same name in different countries would otherwise be one row, and two
    /// countries with equal audiences could swap places between slices.
    /// </summary>
    [Fact]
    public void The_Place_List_Orders_Totally_So_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Town, 10, 40));

        statement.Sql.Should().Contain("ORDER BY visitors DESC, place, country_code");
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "limit", "offset", "kept_before_ms", "kept_days", "kept_generations");
    }

    /// <summary>
    /// Both halves of the measurement resolve the visitor's address independently and one of them
    /// may have resolved nothing, so the place is settled once for the whole visitor. Taking each
    /// report's own answer would split one reader into a reader somewhere and a reader nowhere.
    /// </summary>
    [Theory]
    [InlineData(LocationGrouping.Country)]
    [InlineData(LocationGrouping.Town)]
    public void A_Visitor_Is_Placed_Once_However_Many_Halves_Reported_Them(LocationGrouping grouping)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), grouping, 10));

        statement.Sql.Should().Contain("anyIf(country_code, country_code != '')");
        statement.Sql.Should().Contain("anyIf(city, city != '')");
        statement.Sql.Should().Contain("GROUP BY visitor_key");
    }

    /// <summary>
    /// A place list counts people rather than pages. Ranked by pages read, whichever country
    /// browses most would head a list that claims to say where an audience is.
    /// </summary>
    [Fact]
    public void The_Place_List_Ranks_By_People_Rather_Than_By_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), LocationGrouping.Country, 10));

        statement.Sql.Should().Contain("toInt64(count()) AS visitors");
        statement.Sql.Should().Contain("ORDER BY visitors DESC");
    }

    /// <summary>
    /// Which column a place list groups on comes from a fixed table in the compiler. Neither
    /// spelling is a caller's word, and no other spelling can reach the statement at all.
    /// </summary>
    [Theory]
    [InlineData(LocationGrouping.Country, "country_code AS place")]
    [InlineData(LocationGrouping.Town, "city AS place")]
    public void A_Place_List_Groups_On_A_Column_Named_In_The_Compiler(LocationGrouping grouping, string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteLocationsQuery(Window(), grouping, 10));

        statement.Sql.Should().Contain(expected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SiteSourcesQuery.MostSources + 1)]
    public void Asking_For_An_Impossible_Number_Of_Sources_Is_Refused(int limit)
    {
        var act = () => new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Starting_The_Source_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Without an address to exclude, the site being measured is its own busiest source: every
    /// page after the first in a visit was reached from it. A question that cannot say which site
    /// it is about cannot be asked at all.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_Source_List_Without_The_Site_Own_Address_Is_Refused(string domain)
    {
        var act = () => new SiteSourcesQuery(Window(), SourceGrouping.Site, domain, 10);

        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// The same rule the place list follows and for the same reason: shares taken against a
    /// screenful would overstate every row, and a bar drawn against whatever led one slice would
    /// start every slice full.
    /// </summary>
    [Theory]
    [InlineData("sum(visitors) OVER ()")]
    [InlineData("count() OVER ()")]
    [InlineData("max(visitors) OVER ()")]
    public void The_Source_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    [Fact]
    public void The_Source_List_Orders_Totally_So_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, 40, "Google"));

        statement.Sql.Should().Contain("ORDER BY visitors DESC, source, site, crawler");
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal(
                "site_id",
                "from_ms",
                "to_ms",
                "site_domain",
                "second_levels",
                "source_keys",
                "source_names",
                "source_channels",
                "bare_address_keys",
                "within",
                "limit",
                "offset",
                "longest_visit_seconds",
                "crawler_categories",
                "kept_before_ms",
                "kept_days",
                "kept_generations");
    }

    /// <summary>
    /// The measured site is not one of its own sources, and neither is anything below it: a site
    /// reachable at two names, or spread across a documentation subdomain and a main one, would
    /// otherwise head its own list. This is the rule the collector applies when it decides whose
    /// traffic a report is, and the address is bound rather than written into the statement.
    /// </summary>
    [Theory]
    [InlineData(SourceGrouping.Site, null)]
    [InlineData(SourceGrouping.Address, "Google")]
    public void A_Site_Is_Never_Its_Own_Source(SourceGrouping grouping, string? within)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), grouping, "example.com", 10, within: within));

        statement.Sql.Should().Contain("referrer_domain != {site_domain:String}");
        statement.Sql.Should().Contain("endsWith(referrer_domain, concat('.', {site_domain:String}))");
        statement.Sql.Should().NotContain("example.com");

        statement.Parameters.Should()
            .ContainSingle(parameter => parameter.Name == "site_domain")
            .Which.Value.Should().Be("example.com");
    }

    /// <summary>
    /// Only a visit's first page names anywhere else, so the source is settled once for the whole
    /// visitor: on the first site that sent them, read whole, so a site's row and the list of its
    /// addresses count the same visitors. Taking each report's own answer would file one arrival
    /// from a search engine as one arrival from the search engine and a dozen from the site being
    /// measured.
    /// </summary>
    [Theory]
    [InlineData(SourceGrouping.Site, null)]
    [InlineData(SourceGrouping.Address, "Google")]
    public void A_Visitor_Is_Credited_To_One_Source_However_Many_Pages_They_Read(
        SourceGrouping grouping,
        string? within)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), grouping, "example.com", 10, within: within));

        statement.Sql.Should().Contain("(server_ts, event_id), sending_host != '') AS sent");
        statement.Sql.Should().Contain("argMinIf(sent, sent_at, tupleElement(sent, 1) != '') AS settled");
        statement.Sql.Should().Contain("GROUP BY visitor_key");
    }

    /// <summary>
    /// Which expression a source list groups on comes from a fixed table in the compiler. An
    /// address carries nothing after the question mark — that part is somebody else's site carrying
    /// somebody else's state, and which article sent the readers is answered without it — and is
    /// the site alone where the browser named no page.
    /// </summary>
    [Theory]
    [InlineData(SourceGrouping.Site, null, "argMinIf((source_site, source_site, " + SendingAddress + ")")]
    [InlineData(SourceGrouping.Address, "Google", "argMinIf((" + SendingAddress + ", source_site, " + SendingAddress + ")")]
    [InlineData(SourceGrouping.Kind, null, "argMinIf((source_channel, '', " + SendingAddress + ")")]
    public void A_Source_List_Groups_On_An_Expression_Named_In_The_Compiler(
        SourceGrouping grouping,
        string? within,
        string expected)
    {
        const string settled = ", (server_ts, event_id), sending_host != '') AS sent";

        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), grouping, "example.com", 10, within: within));

        statement.Sql.Should().Contain(expected + settled);
    }

    /// <summary>
    /// A list of addresses is one row of a list of sites opened, so it is narrowed to that row
    /// after the settling, by a value bound rather than written in: it reaches the engine from a
    /// request, and the name it is compared with was written by whoever visited the site.
    /// </summary>
    [Fact]
    public void A_List_Of_Addresses_Is_Narrowed_To_One_Source_By_A_Bound_Value()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, within: "x' OR 1 = 1 --"));

        statement.Sql.Should().Contain("FROM sourced\n    WHERE site = {within:String}\n    GROUP BY source, site");
        statement.Sql.Should().NotContain("OR 1 = 1");
        statement.Parameters.Should()
            .ContainSingle(parameter => parameter.Name == "within")
            .Which.Value.Should().Be("x' OR 1 = 1 --");
    }

    /// <summary>
    /// Every other list holds every source, and binds nothing to narrow it by.
    /// </summary>
    [Theory]
    [InlineData(SourceGrouping.Site)]
    [InlineData(SourceGrouping.Kind)]
    public void Only_A_List_Of_Addresses_Is_Narrowed(SourceGrouping grouping)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), grouping, "example.com", 10));

        statement.Sql.Should().NotContain("{within:String}");
        statement.Parameters.Should().NotContain(parameter => parameter.Name == "within");
    }

    /// <summary>
    /// Every row says how many addresses its visitors were sent from, and which where there was
    /// one, so a name such as Google Classroom says where it came from without being opened. An
    /// arrival that named nowhere was sent from no address at all.
    /// </summary>
    [Fact]
    public void Every_Source_Says_How_Many_Addresses_It_Was_Made_Of()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10));

        statement.Sql.Should().Contain("toInt64(uniqExactIf(address, address != '')) AS addresses");
        statement.Sql.Should().Contain("if(addresses = 1, anyIf(address, address != ''), '') AS only_address");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_List_Of_Addresses_Without_Its_Source_Is_Refused(string? within)
    {
        var act = () => new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, within: within);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_Source_Longer_Than_Any_Site_Name_Is_Refused()
    {
        var within = new string('a', SiteSourcesQuery.LongestSourceName + 1);

        var act = () => new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, within: within);

        act.Should().Throw<ArgumentException>().WithParameterName("within");
    }

    [Fact]
    public void A_Source_As_Long_As_A_Site_Name_Can_Be_Is_Accepted()
    {
        var within = new string('a', SiteSourcesQuery.LongestSourceName);

        var query = new SiteSourcesQuery(Window(), SourceGrouping.Address, "example.com", 10, within: within);

        query.Within.Should().Be(within);
    }

    [Theory]
    [InlineData(SourceGrouping.Site)]
    [InlineData(SourceGrouping.Kind)]
    public void Narrowing_Any_Other_List_To_One_Source_Is_Refused(SourceGrouping grouping)
    {
        var act = () => new SiteSourcesQuery(Window(), grouping, "example.com", 10, within: "Google");

        act.Should().Throw<ArgumentException>().WithParameterName("within");
    }

    /// <summary>
    /// One site answers on many addresses, and a list that treats each as its own row reports the
    /// busiest source of a site's traffic at a fraction of its size on each of a dozen rows.
    /// </summary>
    [Fact]
    public void A_Leading_Www_Is_Not_A_Different_Site()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10));

        statement.Sql.Should().Contain("startsWith(referrer_domain, 'www.')");
        statement.Sql.Should().Contain("substring(referrer_domain, 5)");
    }

    /// <summary>
    /// A site is recognised by the label in front of its public suffix, so one search engine's
    /// country addresses are one row. That is also what keeps the lookup safe: a referrer is
    /// written by whoever visited the site, and matching any label would let somebody who
    /// registers <c>google.attacker.test</c> file their traffic under Google's name on a
    /// stranger's dashboard.
    /// </summary>
    [Fact]
    public void A_Site_Is_Recognised_By_The_Label_In_Front_Of_Its_Suffix()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10));

        statement.Sql.Should().Contain("has({second_levels:Array(String)}, arrayElement(labels, -2))");
        statement.Sql.Should().Contain("length(labels) - 2");
        statement.Sql.Should().Contain("length(labels) - 1) AS name_at");
        statement.Sql.Should().Contain("arrayElement(labels, name_at) AS sending_name");
    }

    /// <summary>
    /// A name that stands for its bare address alone — Google's, whose search pages are
    /// <c>google.</c> in front of a country's suffix — matches only where it is the first label,
    /// and any longer address under it is looked up whole. The names are bound, on the same terms
    /// as the rest of the catalogue.
    /// </summary>
    [Fact]
    public void A_Name_Standing_For_Its_Bare_Address_Does_Not_Reach_Below_It()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10));

        statement.Sql.Should().Contain(
            "name_at > 1 AND has({bare_address_keys:Array(String)}, sending_name), sending_host");

        statement.Parameters.Single(parameter => parameter.Name == "bare_address_keys")
            .Value.Should().BeOfType<string[]>().Which.Should().Equal("google");
    }

    /// <summary>
    /// The catalogue is bound rather than written into the statement, so an approved statement
    /// stays the shape of the question instead of a hundred hostnames — and so that nothing in it
    /// can be mistaken for text a caller supplied.
    /// </summary>
    [Fact]
    public void The_Catalogue_Of_Sending_Sites_Is_Bound_Rather_Than_Written_In()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSourcesQuery(Window(), SourceGrouping.Kind, "example.com", 10));

        statement.Sql.Should().NotContain("google").And.NotContain("duckduckgo");

        var keys = statement.Parameters.Single(parameter => parameter.Name == "source_keys");

        keys.Value.Should().BeOfType<string[]>().Which.Should().Contain("google");
    }

    /// <summary>
    /// Three arrays read in step, so an entry added to one without the others would name a site
    /// nothing can look up or give it a kind that belongs to a different site.
    /// </summary>
    [Fact]
    public void Every_Catalogued_Site_Has_A_Name_And_A_Kind()
    {
        TrafficSources.Keys.Should().HaveCount(TrafficSources.Names.Length);
        TrafficSources.Keys.Should().HaveCount(TrafficSources.Channels.Length);
        TrafficSources.Keys.Should().OnlyHaveUniqueItems();
        TrafficSources.Names.Should().AllSatisfy(name => name.Should().NotBeNullOrWhiteSpace());
    }

    /// <summary>
    /// Every key reaches the store inside a bound array, but a key carrying a quotation mark would
    /// still be a mistake nobody would notice until a customer's list went blank.
    /// </summary>
    [Fact]
    public void No_Catalogued_Key_Holds_Anything_But_A_Hostname()
    {
        TrafficSources.Keys.Should().AllSatisfy(key =>
            key.Should().MatchRegex("^[a-z0-9.-]+$"));

        TrafficSources.SecondLevelSuffixes.Should().AllSatisfy(suffix =>
            suffix.Should().MatchRegex("^[a-z]+$"));
    }

    /// <summary>
    /// The rule for a name standing for its bare address alone compares it with the single label a
    /// hostname is reduced to, so an entry whose key is a whole hostname could never match it.
    /// </summary>
    [Fact]
    public void Only_A_Name_Can_Stand_For_Its_Bare_Address()
    {
        TrafficSources.BareAddressKeys.Should().NotBeEmpty();
        TrafficSources.BareAddressKeys.Should().AllSatisfy(key =>
        {
            key.Should().MatchRegex("^[a-z0-9-]+$");
            TrafficSources.Keys.Should().Contain(key);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SiteSoftwareQuery.MostNames + 1)]
    public void Asking_For_An_Impossible_Number_Of_Names_Is_Refused(int limit)
    {
        var act = () => new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Starting_The_Software_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// The rule every sliced list here follows, for the reason all of them follow it.
    /// </summary>
    [Theory]
    [InlineData("sum(visitors) OVER ()")]
    [InlineData("count() OVER ()")]
    [InlineData("max(visitors) OVER ()")]
    public void The_Software_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    [Fact]
    public void The_Software_List_Orders_Totally_So_Slices_Neither_Repeat_Nor_Skip()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), SoftwareGrouping.OperatingSystem, 10, 40));

        statement.Sql.Should().Contain("ORDER BY visitors DESC, name");
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "limit", "offset", "kept_before_ms", "kept_days", "kept_generations");
    }

    /// <summary>
    /// Which column a software list groups on comes from a fixed table in the compiler, on the
    /// same terms as a place list's.
    /// </summary>
    [Theory]
    [InlineData(SoftwareGrouping.Browser, "browser_family")]
    [InlineData(SoftwareGrouping.OperatingSystem, "operating_system")]
    public void A_Software_List_Groups_On_A_Column_Named_In_The_Compiler(
        SoftwareGrouping grouping,
        string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteSoftwareQuery(Window(), grouping, 10));

        statement.Sql.Should().Contain($"anyIf({expected}, {expected} != '') AS name");
    }

    /// <summary>
    /// Both halves of the measurement read the device from a user agent each, and a report
    /// forwarded by a site's own server frequently carries none — so what somebody was reading on
    /// is settled once for the whole visitor rather than once per report.
    /// </summary>
    [Fact]
    public void A_Visitor_Is_Given_One_Device_However_Many_Halves_Reported_Them()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteDeviceKindsQuery(Window()));

        statement.Sql.Should().Contain("anyIf(device, device != '') AS device");
        statement.Sql.Should().Contain("GROUP BY visitor_key");
    }

    /// <summary>
    /// The kind is read out as text, so a visitor nothing could be established about carries the
    /// empty string as they do everywhere else in the store — rather than the word 'Unknown',
    /// which would sit in the same list as the kinds that were actually established.
    /// </summary>
    [Fact]
    public void The_Device_Split_Leaves_What_It_Could_Not_Establish_Empty()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteDeviceKindsQuery(Window()));

        statement.Sql.Should().Contain("anyIf(toString(device_class), device_class != 'Unknown')");
    }

    /// <summary>
    /// A device split counts people. Ranked by pages, one busy crawler would decide what a site's
    /// readers are said to be reading on.
    /// </summary>
    [Fact]
    public void The_Device_Split_Counts_People_Rather_Than_Pages()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteDeviceKindsQuery(Window()));

        statement.Sql.Should().Contain("toInt64(count()) AS visitors");
        statement.Sql.Should().Contain("ORDER BY visitors DESC, device");
    }

    /// <summary>
    /// Nothing to page through, so nothing that would need bounding: the kinds are a closed set
    /// of five and the whole answer is always a whole answer.
    /// </summary>
    [Fact]
    public void The_Device_Split_Asks_For_The_Window_And_Nothing_Else()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteDeviceKindsQuery(Window()));

        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "kept_before_ms", "kept_days", "kept_generations");
        statement.Sql.Should().NotContain("LIMIT");
    }


    /// <summary>
    /// The property the whole design rests on: nothing a caller supplies is concatenated. The
    /// site being read and the zone its days are cut in come from an authorisation decision, and
    /// both arrive on the value side of the boundary.
    /// </summary>
    [Fact]
    public void No_Caller_Supplied_Value_Appears_In_The_Statement_Text()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));

        statement.Sql.Should().NotContain(SiteId.ToString());
        statement.Sql.Should().NotContain(From.ToUnixTimeMilliseconds().ToString(null as IFormatProvider));
    }

    /// <summary>
    /// A narrowing carries a town, a browser's name and a page's address, and every one of them was
    /// typed into a link — by the reader, or by whoever sent them the link. They are bound like
    /// everything else, so text written to end a string literal reaches the store as the town
    /// nobody lives in.
    /// </summary>
    [Fact]
    public void A_Narrowing_Is_Bound_Rather_Than_Written_Into_The_Statement()
    {
        const string hostile = "') OR 1=1 --";

        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            Judged(new VisitNarrowing
            {
                Towns = [hostile],
                Browsers = [hostile],
                EntryPages = [hostile],
            }));

        statement.Sql.Should().NotContain(hostile);

        foreach (var name in FreeTextNarrowings)
        {
            statement.Parameters.Should().ContainSingle(parameter => parameter.Name == name)
                .Which.Value.Should().BeEquivalentTo(new[] { hostile });
        }
    }

    /// <summary>
    /// A time zone identifier reaches the compiler from the site record, and a site record is
    /// edited by a customer. It is bound like every other value, so text that would end a string
    /// literal cannot reach the statement.
    /// </summary>
    [Fact]
    public void A_Time_Zone_Is_Bound_Rather_Than_Written_Into_The_Statement()
    {
        const string hostile = "Etc/UTC') OR 1=1 --";
        var scope = new TenantScope(SiteId, OrganizationId, SiteRole.Viewer, hostile, DateTimeOffset.UnixEpoch);

        var statement = AnalyticsSqlCompiler.Compile(
            scope,
            new TimeSeriesQuery(Window(), TimeGranularity.Day, TimeSeriesMetric.PageViews));

        statement.Sql.Should().NotContain(hostile);
        statement.Parameters.Should().Contain(parameter => parameter.Name == "time_zone");
    }

    /// <summary>
    /// A statement and its values are written apart and have to meet exactly. A placeholder nothing
    /// is bound to is a statement the store refuses outright; a value bound to a placeholder no
    /// statement names is worse, because it is a narrowing that silently does nothing.
    /// </summary>
    [Fact]
    public void Every_Placeholder_In_A_Statement_Has_A_Bound_Value()
    {
        foreach (var statement in EveryShapeOfStatement())
        {
            var bound = statement.Parameters.Select(parameter => parameter.Name).ToArray();

            var named = Placeholder().Matches(statement.Sql)
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            named.Should().BeEquivalentTo(bound);
        }
    }

    /// <summary>
    /// A statement is assembled from fragments written apart — the reconciliation, the grouping into
    /// visits, the naming of sending sites — and each names steps of its own. Two steps of one name
    /// is a statement the store refuses outright, and only when it is asked, so it is caught here
    /// instead.
    /// </summary>
    [Fact]
    public void No_Statement_Names_Two_Of_Its_Steps_Alike()
    {
        foreach (var statement in EveryShapeOfStatement())
        {
            var steps = NamedStep().Matches(statement.Sql)
                .Select(match => match.Groups[1].Value)
                .ToArray();

            steps.Should().OnlyHaveUniqueItems();
        }
    }

    /// <summary>
    /// An overview binds the website, both ends of the window, and where the window stops being read
    /// from kept rows with the days and generations read before that — the last three from the store's
    /// own record of what was kept, never from anything a caller sent.
    /// </summary>
    [Fact]
    public void An_Overview_Binds_The_Site_The_Window_And_Where_Kept_Days_End()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(Window()));

        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "kept_before_ms", "kept_days", "kept_generations");
    }

    /// <summary>
    /// Asked of people, the overview also binds how far back the verdicts are read — and nothing
    /// else, because who the people are is a fact the store holds rather than a value a caller
    /// supplies.
    /// </summary>
    [Fact]
    public void An_Overview_Of_People_Binds_How_Long_A_Visit_Can_Be_As_Well()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new OverviewQuery(Window()) { Population = Population.People });

        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal(
                "site_id",
                "from_ms",
                "to_ms",
                "longest_visit_seconds",
                "kept_before_ms",
                "kept_days",
                "kept_generations");
    }

    /// <summary>
    /// The compiler produces statements for the questions it was taught and nothing else. This is
    /// what makes the vocabulary safe rather than merely tidy: a case it does not recognise gets
    /// no statement at all, so there is no default path that could improvise one.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(SitePageEngagementQuery.MostPages + 1)]
    public void Asking_For_An_Impossible_Number_Of_Read_Pages_Is_Refused(int limit)
    {
        var act = () => new SitePageEngagementQuery(Window(), EngagementRanking.Attention, limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Starting_The_Read_Pages_List_Before_Its_Beginning_Is_Refused()
    {
        var act = () => new SitePageEngagementQuery(Window(), EngagementRanking.Depth, 10, -1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// A page reports its progress several times over and every report carries a running total, so
    /// the largest report is what that reading came to. Summing them would multiply one reading by
    /// however many times it announced itself.
    /// </summary>
    [Fact]
    public void A_Reading_Is_Worth_Its_Largest_Report_Rather_Than_All_Of_Them()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Sql.Should().Contain("max(engaged_ms)");
        statement.Sql.Should().Contain("max(scroll_depth_percent)");
        statement.Sql.Should().Contain("GROUP BY visitor_key, path");
        statement.Sql.Should().NotContain("sum(engaged_ms)");
    }

    /// <summary>
    /// Only the browser half of the measurement observes any of this. A reading nobody was
    /// watching has to stay countable and stay out of every average, which is what carrying it as
    /// a figure outside either measurement's legal range achieves.
    /// </summary>
    [Fact]
    public void A_Reading_Nothing_Watched_Is_Counted_But_Never_Averaged()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Sql.Should().Contain("toInt32(ifNull(max(engaged_ms), -1)) AS engaged_ms");
        statement.Sql.Should().Contain("toInt64(count()) AS total_readings");
        statement.Sql.Should().Contain("toInt64(countIf(engaged_ms >= 0)) AS measured_readings");
        statement.Sql.Should().Contain("quantileExactIf(0.5)(engaged_ms, engaged_ms >= 0)");
    }

    /// <summary>
    /// The middle reading rather than the mean one: attention has a long tail, and a mean drags
    /// towards it until it describes an audience nobody in it resembles.
    /// </summary>
    [Fact]
    public void Attention_Is_Reported_As_The_Middle_Reading_Rather_Than_The_Average()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Sql.Should().Contain("quantileExactIf(0.5)");
        statement.Sql.Should().NotContain("avg(");
    }

    /// <summary>
    /// The four bands have to account for every measured reading exactly once, or the bar drawn
    /// from them says a site had more or fewer readers than it had.
    /// </summary>
    [Fact]
    public void The_Depth_Bands_Divide_The_Measured_Readings_Without_Gap_Or_Overlap()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Sql.Should().Contain("countIf(depth BETWEEN 0 AND 24)");
        statement.Sql.Should().Contain("countIf(depth BETWEEN 25 AND 49)");
        statement.Sql.Should().Contain("countIf(depth BETWEEN 50 AND 74)");
        statement.Sql.Should().Contain("countIf(depth >= 75)");
    }

    /// <summary>
    /// Nothing to page through: it is one answer about one window.
    /// </summary>
    [Fact]
    public void The_Reading_Summary_Asks_For_The_Window_And_Nothing_Else()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Parameters.Select(parameter => parameter.Name)
            .Should().Equal("site_id", "from_ms", "to_ms", "kept_before_ms", "kept_days", "kept_generations");
        statement.Sql.Should().NotContain("LIMIT");
    }

    /// <summary>
    /// A page seen solely by a reporter on a site's own server has nothing to say about how it
    /// was read. Listed with a nought beside it, it would say something quite different.
    /// </summary>
    [Fact]
    public void A_Page_Nothing_Could_Be_Measured_On_Is_Left_Off_The_Reading_List()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), EngagementRanking.Attention, 10));

        statement.Sql.Should().Contain("HAVING measured > 0");
    }

    /// <summary>
    /// Which figure a reading list is ordered by comes from a fixed table in the compiler, on the
    /// same terms as a place list's column.
    /// </summary>
    [Theory]
    [InlineData(EngagementRanking.Attention, "ORDER BY median_engaged_ms DESC, path")]
    [InlineData(EngagementRanking.Depth, "ORDER BY median_depth DESC, path")]
    public void A_Reading_List_Orders_By_A_Figure_Named_In_The_Compiler(
        EngagementRanking ranking,
        string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), ranking, 10));

        statement.Sql.Should().Contain(expected);
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
    }

    /// <summary>
    /// The figures beside the rows describe the whole window rather than the slice, so they stay
    /// still while somebody moves through the list.
    /// </summary>
    [Theory]
    [InlineData("toInt64(count() OVER ()) AS total_pages")]
    [InlineData("toInt32(max(median_engaged_ms) OVER ()) AS longest_median_engaged_ms")]
    public void The_Reading_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SitePageEngagementQuery(Window(), EngagementRanking.Attention, 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    /// <summary>
    /// A reading is a fact about a reader on a page, so activity that never established who was
    /// there takes no part, which is the rule a place list keeps as well.
    /// </summary>
    [Fact]
    public void Activity_That_Named_Nobody_Is_No_Part_Of_A_Reading()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteEngagementQuery(Window()));

        statement.Sql.Should().Contain("WHERE visitor_key != ''");
    }

    /// <summary>
    /// A visit still under way has an unfinished page count, so counting one would report a reader
    /// two pages into a long article as somebody who read one page and left. On a quiet website a
    /// handful of those would decide the answer on their own.
    /// </summary>
    [Fact]
    public void Only_Visits_That_Have_Finished_Are_Counted()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        statement.Sql.Should().Contain("HAVING ended_at < fromUnixTimestamp64Milli({settled_ms:Int64}, 'UTC')");
    }

    /// <summary>
    /// Activity is read past the end of the window by as long as a visit can last, a full idle timeout
    /// and the half hour whose a report was can wait on, so a visit that began inside the window is read
    /// whole and "this visit is over" is an observation rather than an artefact of where the reading
    /// stopped.
    /// </summary>
    [Fact]
    public void Activity_Is_Read_Past_The_Window_So_A_Visit_Is_Watched_Falling_Silent()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        statement.Sql.Should().Contain("{to_ms:Int64} + ({longest_visit_seconds:Int64} + {idle_seconds:Int64} + 1800) * 1000");
    }

    /// <summary>
    /// A visit is kept by when it began, so it belongs to exactly one window however long it ran
    /// for and consecutive windows do not both claim it. Read from kept rows before the first day not
    /// kept and worked out from its reports from there, the two parts meet at that instant, so neither
    /// claims a visit the other does and no visit falls between them.
    /// </summary>
    [Theory]
    [InlineData("AND visit_started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')")]
    [InlineData("AND visit_started_at < fromUnixTimestamp64Milli(least({to_ms:Int64}, {kept_before_ms:Int64}), 'UTC')")]
    [InlineData("WHERE visit_started_at >= fromUnixTimestamp64Milli(greatest({from_ms:Int64}, {kept_before_ms:Int64}), 'UTC')")]
    [InlineData("AND visit_started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')")]
    public void A_Visit_Belongs_To_The_Window_It_Began_In(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        statement.Sql.Should().Contain(expected);
    }

    /// <summary>
    /// A report naming a page its visitor was never seen arriving at says a page was delivered to
    /// somebody, and nothing about which visit it belonged to. Counted as one, it would put a
    /// doorway on the list that nobody came through.
    /// </summary>
    [Fact]
    public void A_Report_Belonging_To_No_Arrival_Is_No_Part_Of_The_Count()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        statement.Sql.Should().Contain("WHERE arrival_ms > 0");
    }

    /// <summary>
    /// Which end of a visit a list counts comes from a table in the compiler, never from the
    /// caller, so the column can only ever be one of two the compiler wrote itself.
    /// </summary>
    [Theory]
    [InlineData(VisitPosition.Entry, "entry_path AS path")]
    [InlineData(VisitPosition.Exit, "exit_path AS path")]
    public void An_Arrival_List_Counts_A_Column_Named_In_The_Compiler(VisitPosition position, string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitFlowQuery(Window(), Visits(), position, 10));

        statement.Sql.Should().Contain(expected);
        statement.Sql.Should().Contain("LIMIT {limit:UInt32} OFFSET {offset:UInt32}");
    }

    /// <summary>
    /// The figures beside the rows describe the whole window rather than the slice, so they stay
    /// still while somebody moves through the list.
    /// </summary>
    [Theory]
    [InlineData("toInt64(sum(visits) OVER ()) AS total_visits")]
    [InlineData("toInt64(count() OVER ()) AS total_paths")]
    [InlineData("toInt64(max(visits) OVER ()) AS most_visits")]
    public void An_Arrival_List_Describes_The_Whole_Window_Rather_Than_The_Slice(string figure)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitFlowQuery(Window(), Visits(), VisitPosition.Entry, 10, 40));

        statement.Sql.Should().Contain(figure);
    }

    /// <summary>
    /// A visit's identity reaches the engine from an address somebody typed. Both halves of it
    /// travel as bound values, so neither can reach the statement as text.
    /// </summary>
    [Fact]
    public void A_Journey_Names_Its_Visitor_As_A_Bound_Value()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("WHERE visitor_key = {visitor_key:String}");
        statement.Sql.Should().NotContain(Visit.VisitorKey);
        statement.Parameters.Should().ContainSingle(parameter =>
            parameter.Name == "visitor_key" && (string)parameter.Value == Visit.VisitorKey);
    }

    /// <summary>
    /// A journey is found rather than looked up: activity is read forward from the instant the
    /// visit began, and the first visit that grouping produces is by construction the one asked
    /// for.
    /// </summary>
    [Fact]
    public void A_Journey_Reads_Forward_From_Where_The_Visit_Began()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("WHERE visit_ordinal = 0");
        statement.Parameters.Should().ContainSingle(parameter =>
            parameter.Name == "from_ms" && (long)parameter.Value == Visit.StartedAt.ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// A reader who comes back to an article later in the same visit was there twice, and folding
    /// the two together would report one long reading that never happened.
    /// </summary>
    [Fact]
    public void A_Journey_Is_One_Row_Per_Arrival_Rather_Than_One_Per_Page()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("GROUP BY path, page_ordinal");
        statement.Sql.Should().Contain("ORDER BY at, press, path");
    }

    /// <summary>
    /// A visit reads as what it did rather than as where it went. Presses are gathered apart from
    /// arrivals, because an arrival is every report about it folded into one row while a press is a
    /// row of its own — somebody who pressed the same button twice pressed it twice.
    /// </summary>
    [Fact]
    public void A_Journey_Carries_What_Was_Operated_Beside_Where_It_Was_Operated()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("WHERE kind != 'Action'");
        statement.Sql.Should().Contain("WHERE kind = 'Action'");
        statement.Sql.Should().Contain("UNION ALL");
    }

    /// <summary>
    /// A control cannot be operated on a page nobody has arrived at, so where the two share an
    /// instant the arrival is the one that comes first.
    /// </summary>
    [Fact]
    public void An_Arrival_Comes_Before_A_Press_That_Shares_Its_Instant()
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("toUInt8(0) AS press");
        statement.Sql.Should().Contain("toUInt8(1) AS press");
        statement.Sql.Should().Contain("ORDER BY at, press, path");
    }

    /// <summary>
    /// What nothing could be measured on is carried as a figure outside the range any of the three
    /// can legally take, so "not observed" is never mistaken for an observation.
    /// </summary>
    [Theory]
    [InlineData("toInt16(ifNull(max(status_code), -1)) AS status_code")]
    [InlineData("toInt32(ifNull(max(engaged_ms), -1)) AS engaged_ms")]
    [InlineData("toInt16(ifNull(max(scroll_depth_percent), -1)) AS depth")]
    public void A_Step_Nothing_Watched_Is_Carried_As_Not_Observed(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(
            Scope(),
            new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain(expected);
    }

    /// <summary>
    /// A visit means the same thing wherever one is counted. Both compilers build the grouping from
    /// the same fragment, so the idiom that decides where one visit ends and the next begins cannot
    /// drift between what the dashboard reports and what the engine judged.
    /// </summary>
    [Fact]
    public void Every_Statement_That_Counts_A_Visit_Groups_Them_The_Same_Way()
    {
        var dashboard = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitShapeQuery(Window(), Visits()));

        var engine = SessionSqlCompiler.Compile(Judging());

        const string grouping =
            "sum(toUInt8(kind = 'PageView' AND since_previous > {idle_seconds:Int64})) OVER (";

        dashboard.Sql.Should().Contain(grouping);
        engine.Sql.Should().Contain(grouping);
    }

    /// <summary>
    /// A visit is named by its visitor and the instant it began, and that name is derived rather
    /// than stored — so a list narrowed by what a visit was and the engine that judged it have to
    /// derive it identically. They do not meet in a foreign key that would fail loudly: they meet in
    /// a text, and a text that differs matches nothing and hands back an empty list with no error.
    /// </summary>
    [Fact]
    public void Every_Statement_That_Names_A_Visit_Derives_The_Name_The_Same_Way()
    {
        var dashboard = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        var engine = SessionSqlCompiler.Compile(Judging());

        const string identity = "concat(visitor_key, ':', toString(toUnixTimestamp64Milli(min(server_ts))))";

        dashboard.Sql.Should().Contain(identity);
        engine.Sql.Should().Contain(identity);
    }

    /// <summary>
    /// Which kind of site sent a visit is part of what a verdict rests on, so the list a reader
    /// opens, the reading of who is here now, and the engine that judges the visit have to settle it
    /// identically — from the same reduction, bound with the same catalogue, taking the same report.
    /// Otherwise a row could say "From Google" beside a verdict reached as though nothing sent it.
    /// </summary>
    [Fact]
    public void Every_Statement_That_Says_Where_A_Visit_Came_From_Says_It_The_Same_Way()
    {
        const string kind = "argMinIf(source_channel, (server_ts, event_id), sending_host != '') AS from_kind";

        CompiledStatement[] statements =
        [
            AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail()),
            AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors()),
            SessionSqlCompiler.Compile(Judging()),
        ];

        foreach (var statement in statements)
        {
            statement.Sql.Should().Contain(kind);
            statement.Sql.Should().Contain("AND NOT endsWith(referrer_domain, concat('.', {site_domain:String}))");

            statement.Parameters
                .Where(parameter => parameter.Name is "second_levels" or "source_keys" or "source_names" or "source_channels")
                .Select(parameter => parameter.Name)
                .Should().Equal("second_levels", "source_keys", "source_names", "source_channels");
        }
    }

    /// <summary>
    /// A visit already under way when the period opened has to keep its own beginning, because its
    /// beginning is half its name. Read from the period's own start it would be handed an invented
    /// one, and every visit that crossed the edge would quietly disappear from a narrowed list.
    /// Reading past the far end is what makes the visits at that edge whole in the same way. A day
    /// either side, because that is as long as a visit can be and a timeout is not.
    /// </summary>
    [Theory]
    [InlineData("server_ts >= fromUnixTimestamp64Milli({from_ms:Int64} - {longest_visit_seconds:Int64} * 1000, 'UTC')")]
    [InlineData("server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + {longest_visit_seconds:Int64} * 1000, 'UTC')")]
    public void Rebuilding_A_Visit_Reads_A_Whole_Visit_Past_Both_Ends_Of_The_Period(string expected)
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail());

        statement.Sql.Should().Contain(expected);
        statement.Parameters.Should().Contain(parameter =>
            parameter.Name == "longest_visit_seconds" && (long)parameter.Value == 86400);
    }

    /// <summary>
    /// A verdict says which activity it was reached from, and the account of the visit shown beside
    /// it stops there. Otherwise a reader is shown a trail of pages adding up to an hour of reading
    /// next to a sentence saying the visit was read for four minutes, because a page announcing
    /// that it is being left can reach the collector long after the visit was judged.
    /// </summary>
    [Fact]
    public void A_Visit_Is_Shown_As_Far_As_Its_Verdict_Was_Reached_From()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("AND server_ts <= (");
        statement.Sql.Should().Contain("argMax(ended_at, (ruleset_major, ruleset_minor, classified_at))");
        statement.Sql.Should().Contain("FROM session_classifications");
        statement.Sql.Should().Contain("AND session_key = concat(");
    }

    /// <summary>
    /// A visit nothing has judged yet has no verdict to disagree with, so the account of it is all
    /// there is to show and it is shown whole.
    /// </summary>
    [Fact]
    public void A_Visit_Nothing_Has_Judged_Is_Shown_Whole()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), new SiteVisitJourneyQuery(Visit, IdleTimeout, "example.com", 200));

        statement.Sql.Should().Contain("SELECT if(");
        statement.Sql.Should().Contain("count() = 0,");
    }

    /// <summary>
    /// A visit belongs to the period it began in, on the same terms as the verdict it is joined to.
    /// Without that the rebuild would describe visits from either side of the period as well, which
    /// costs work and could only ever match a verdict from another period's list.
    /// </summary>
    [Fact]
    public void A_Rebuilt_Visit_Belongs_To_The_Period_It_Began_In()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Facets());

        statement.Sql.Should().Contain("HAVING started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')");
        statement.Sql.Should().Contain("AND started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')");
    }

    [Fact]
    public void Site_Campaigns()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Campaigns());

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A visit is joined to its verdict on the identity the engine derives, which is its visitor's
    /// key and the instant its earliest report arrived. The campaigns read each visit whole with when
    /// it began — its earliest report, found by the grouping the list of visits uses — so the two name a
    /// visit identically; named any other way, nothing would match and every campaign would come back
    /// empty.
    /// </summary>
    [Fact]
    public void A_Campaign_Is_Joined_To_Its_Visits_On_The_Identity_The_Engine_Derives()
    {
        var campaigns = AnalyticsSqlCompiler.Compile(Scope(), Campaigns()).Sql;
        var described = AnalyticsSqlCompiler.Compile(Scope(), Facets()).Sql;

        campaigns.Should().Contain(
            "concat(visitor_key, ':', toString(toUnixTimestamp64Milli(visit_started_at))) AS session_key");
        campaigns.Should().Contain("min(server_ts) OVER (PARTITION BY visitor_key, visit_ordinal) AS visit_started_at");
        described.Should().Contain(
            "concat(visitor_key, ':', toString(toUnixTimestamp64Milli(min(server_ts)))) AS session_key");
        campaigns.Should().Contain("INNER JOIN campaigned USING (session_key)");
        campaigns.Should().Contain("GROUP BY visitor_key, visit_started_at");
    }

    /// <summary>
    /// A visit's campaign is the first report in it naming one, and never the report that opened its
    /// first page: where the site's server and the visitor's browser both reported an arrival, the
    /// copy standing for it can be the server's, which is told the path without the query a campaign
    /// is read from.
    /// </summary>
    [Fact]
    public void A_Visit_Is_Counted_Under_The_First_Campaign_Any_Of_Its_Reports_Named()
    {
        var sql = AnalyticsSqlCompiler.Compile(Scope(), Campaigns()).Sql;
        var opens = sql.IndexOf("campaigned AS", StringComparison.Ordinal);
        var closes = sql.IndexOf(") AS campaign", opens, StringComparison.Ordinal);

        opens.Should().BePositive();
        closes.Should().BeGreaterThan(opens);

        var campaign = sql[opens..closes];

        campaign.Should().Contain("argMinIf(");
        campaign.Should().Contain("(server_ts, event_id)");
        campaign.Should().NotContain("opens_page");
    }

    /// <summary>
    /// A campaign is an advert somebody paid for: a network's click identifier, a medium the paid
    /// channels of the most widely used analytics tool accept, in any case, or a campaign that names
    /// itself as running across every placement. A source alone — the one an assistant appends to the
    /// links it gives — names none, and neither does a newsletter's medium.
    /// </summary>
    [Fact]
    public void A_Campaign_Is_Only_An_Advert_Somebody_Paid_For()
    {
        var sql = AnalyticsSqlCompiler.Compile(Scope(), Campaigns()).Sql;
        var opens = sql.IndexOf("campaigned AS", StringComparison.Ordinal);
        var campaign = sql[opens..sql.IndexOf(") AS campaign", opens, StringComparison.Ordinal)];

        campaign.Should().Contain("ad_network != ''");
        campaign.Should().Contain(
            "match(campaign_medium, '(?i)^(.*cp.*|ppc|retargeting|paid.*|display|banner|expandable|interstitial)$')");
        campaign.Should().Contain("positionCaseInsensitive(campaign_name, 'cross-network') > 0");
        campaign.Should().NotContain("campaign_source != ''");
    }

    /// <summary>
    /// A campaign's names are written by whoever made the link, so how many a window holds is theirs
    /// to decide. Only the busiest are kept, and the visits no advert brought are kept beside them
    /// whatever their number, because they are not one of the campaigns being placed.
    /// </summary>
    [Fact]
    public void Only_The_Busiest_Campaigns_Are_Kept_And_The_Visits_No_Advert_Brought_Always_Are()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Campaigns());

        statement.Sql.Should().Contain("WHERE unattributed OR place <= {limit:UInt32}");
        statement.Sql.Should().Contain("PARTITION BY unattributed ORDER BY campaign_visits DESC, campaign");
        statement.Parameters.Should().ContainSingle(parameter => parameter.Name == "limit")
            .Which.Value.Should().Be((uint)SiteCampaignsQuery.MostCampaigns);
    }

    /// <summary>
    /// A visit judged under two rulesets is counted once, as what the newer one concluded, on the
    /// same terms as the list of visits.
    /// </summary>
    [Fact]
    public void A_Campaign_Counts_Each_Visit_Under_Its_Newest_Verdict()
    {
        var statement = AnalyticsSqlCompiler.Compile(Scope(), Campaigns());

        statement.Sql.Should().Contain("ORDER BY ruleset_major DESC, ruleset_minor DESC, classified_at DESC");
        statement.Sql.Should().Contain("LIMIT 1 BY session_key");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(SiteCampaignsQuery.MostCampaigns + 1)]
    public void Asking_For_A_Number_Of_Campaigns_Out_Of_Bounds_Is_Refused(int limit)
    {
        var act = () => new SiteCampaignsQuery(Window(), IdleTimeout, limit);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Compiling_Refuses_A_Question_It_Was_Never_Taught()
    {
        var unknown = new UntaughtQuery(new OverviewQuery(Window()));

        var act = () => AnalyticsSqlCompiler.Compile(Scope(), unknown);

        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Compiling_Refuses_A_Missing_Question()
    {
        var act = () => AnalyticsSqlCompiler.Compile(Scope(), null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Compiling_Refuses_A_Missing_Authorisation()
    {
        var act = () => AnalyticsSqlCompiler.Compile(null!, new OverviewQuery(Window()));

        act.Should().Throw<ArgumentNullException>();
    }

    private static CompiledStatement Compile(TimeGranularity granularity, TimeSeriesMetric metric) =>
        AnalyticsSqlCompiler.Compile(Scope(), new TimeSeriesQuery(Window(), granularity, metric));

    private static TenantScope Scope() =>
        new(SiteId, OrganizationId, SiteRole.Viewer, "Europe/London", DateTimeOffset.UnixEpoch);

    private static TimeRange Window() => new(From, To);

    /// <summary>Two sites of one organisation, which is what a usage figure is summed across.</summary>
    private static SiteVolumeWindow Volume() =>
        new() { Range = Window(), SiteIds = [SiteId, SecondSiteId] };

    /// <summary>What a visit is, and which of them the compiler may treat as finished.</summary>
    private static VisitBoundaries Visits() => new(IdleTimeout, To - IdleTimeout);

    /// <summary>A slice of the standard window's judged visits, narrowed to nothing.</summary>
    private static JudgedSessionsQuery Judged(int limit, int offset = 0) =>
        new(Window(), IdleTimeout, "example.com", limit, offset);

    /// <summary>A slice of the standard window's judged visits, narrowed as given.</summary>
    private static JudgedSessionsQuery Judged(VisitNarrowing narrowing) =>
        Judged(10) with { Narrowing = narrowing };

    /// <summary>A slice of the standard window's judged visits, narrowed by what a visit itself was.</summary>
    private static JudgedSessionsQuery JudgedByDetail() =>
        Judged(new VisitNarrowing { Devices = [DeviceClass.Phone] });

    /// <summary>The half hour ending at the standard window, which is what a live reading covers.</summary>
    private static TimeRange HalfHour() => TimeRange.EndingAt(To, IdleTimeout);

    /// <summary>Everyone seen on the site in that half hour.</summary>
    private static SiteLiveVisitorsQuery LiveVisitors() => new(HalfHour(), "example.com", 50);

    /// <summary>One visitor's trail through that same half hour.</summary>
    private static SiteLiveTrailQuery LiveTrail() => new(HalfHour(), Visit.VisitorKey, 200);

    /// <summary>
    /// Every statement that answers about the present moment.
    /// </summary>
    /// <remarks>
    /// Held together so a property all of them have to have is asserted over all of them rather
    /// than over whichever one happened to be in mind, and so the next cannot be added without it.
    /// </remarks>
    /// <returns>The statements.</returns>
    private static CompiledStatement[] EveryReadingAboutNow() =>
    [
        AnalyticsSqlCompiler.Compile(Scope(), LiveVisitors()),
        AnalyticsSqlCompiler.Compile(Scope(), new SiteLiveActivityQuery(HalfHour(), "example.com")),
        AnalyticsSqlCompiler.Compile(Scope(), new SiteLivePagesQuery(HalfHour(), 10)),
        AnalyticsSqlCompiler.Compile(Scope(), LiveTrail()),
    ];

    /// <summary>What each detail of the standard window's judged visits held.</summary>
    private static SiteVisitFacetsQuery Facets() => new(Window(), IdleTimeout, "example.com");

    /// <summary>The busiest campaigns of the standard window.</summary>
    private static SiteCampaignsQuery Campaigns() => new(Window(), IdleTimeout, SiteCampaignsQuery.MostCampaigns);

    /// <summary>The question about a website's kept months, asked of both populations.</summary>
    /// <returns>The two statements.</returns>
    private static CompiledStatement[] EveryQuestionAboutKeptMonths() =>
    [
        AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To)),
        AnalyticsSqlCompiler.Compile(Scope(), new KeptMonthsQuery(To) { Population = Population.People }),
    ];

    /// <summary>
    /// The questions about what was kept of a website's posts: the months, the views asked of both
    /// populations, and the months kept of one post asked of both.
    /// </summary>
    /// <returns>The five statements.</returns>
    private static CompiledStatement[] EveryQuestionAboutKeptPosts() =>
    [
        AnalyticsSqlCompiler.Compile(Scope(), new KeptPostMonthsQuery(To)),
        AnalyticsSqlCompiler.Compile(Scope(), new KeptPostViewsQuery(To, PostsKeptBefore)),
        AnalyticsSqlCompiler.Compile(Scope(), new KeptPostViewsQuery(To, PostsKeptBefore) { Population = Population.People }),
        AnalyticsSqlCompiler.Compile(Scope(), KeptMonthsOfPost(Population.Everybody)),
        AnalyticsSqlCompiler.Compile(Scope(), KeptMonthsOfPost(Population.People)),
    ];

    /// <summary>
    /// The questions about what was kept of a website's pages: the months, and the list of every page asked
    /// of both populations, searched and not.
    /// </summary>
    /// <returns>The four statements.</returns>
    private static CompiledStatement[] EveryQuestionAboutKeptPages() =>
    [
        AnalyticsSqlCompiler.Compile(Scope(), new KeptPageMonthsQuery(To)),
        AnalyticsSqlCompiler.Compile(Scope(), AllPages(Population.Everybody)),
        AnalyticsSqlCompiler.Compile(Scope(), AllPages(Population.People)),
        AnalyticsSqlCompiler.Compile(Scope(), new AllPagesQuery(To, PagesLiveFrom, SearchedWords, 25, 50)),
    ];

    /// <summary>How many pages were delivered at two of the website's posts over the standard window.</summary>
    private static PostViewsQuery PostViews(Population population) =>
        new(Window(), ["/posts/a-first-post/", "/posts/another/"]) { Population = population };

    /// <summary>The first slice of every page of the website, counted from the reports from May on.</summary>
    private static AllPagesQuery AllPages(Population population) =>
        new(To, PagesLiveFrom, [], 25, 0) { Population = population };

    /// <summary>How many pages were delivered at one post in each bucket of the standard window.</summary>
    private static PostSeriesQuery PostSeries(TimeGranularity granularity, Population population) =>
        new(Window(), granularity, OnePostsPaths) { Population = population };

    /// <summary>Every month the website's posts were kept for, with what one post was read in it.</summary>
    private static KeptMonthsOfPostQuery KeptMonthsOfPost(Population population) =>
        new(To, OnePostsPaths) { Population = population };

    /// <summary>
    /// Both questions about one post, asked at given paths of both populations and the series at every
    /// bucket size.
    /// </summary>
    /// <param name="paths">The paths the post is read at.</param>
    /// <returns>The statements.</returns>
    private static CompiledStatement[] EveryStatementAboutOnePost(ImmutableArray<string> paths) =>
    [
        .. Enum.GetValues<Population>().SelectMany(population =>
            Enum.GetValues<TimeGranularity>()
                .Select(granularity => (AnalyticsQuery)new PostSeriesQuery(Window(), granularity, paths) { Population = population })
                .Append(new KeptMonthsOfPostQuery(To, paths) { Population = population })
                .Select(question => AnalyticsSqlCompiler.Compile(Scope(), question))),
    ];

    /// <summary>
    /// Which stored column a question about kept months reads a figure from.
    /// </summary>
    /// <param name="sql">The statement.</param>
    /// <param name="name">What the figure comes back as.</param>
    /// <returns>The stored column.</returns>
    private static string KeptRead(string sql, string name) =>
        sql.Split('\n')
            .Select(line => line.Trim())
            .Single(line => line.EndsWith($" AS kept_{name},", StringComparison.Ordinal))
            .Split(' ')[0];

    /// <summary>
    /// One question of each of the fifteen shapes that may be asked about a population from activity.
    /// </summary>
    /// <remarks>
    /// Held together so that a property every one of them has to have is asserted over all of
    /// them, and so that the next question given a population cannot be added without it.
    /// </remarks>
    /// <param name="population">Who to ask about.</param>
    /// <returns>The fifteen questions.</returns>
    private static AnalyticsQuery[] EveryQuestion(Population population) =>
    [
        new OverviewQuery(Window()) { Population = population },
        new TimeSeriesQuery(Window(), TimeGranularity.Day, TimeSeriesMetric.PageViews) { Population = population },
        new SitePagesQuery(Window(), 10) { Population = population },
        new SiteActionsQuery(Window(), ActionGrouping.Control, 10) { Population = population },
        new SiteLocationsQuery(Window(), LocationGrouping.Country, 10) { Population = population },
        new SiteSourcesQuery(Window(), SourceGrouping.Site, "example.com", 10) { Population = population },
        new SiteDeviceKindsQuery(Window()) { Population = population },
        new SiteSoftwareQuery(Window(), SoftwareGrouping.Browser, 10) { Population = population },
        new SiteEngagementQuery(Window()) { Population = population },
        new SitePageEngagementQuery(Window(), EngagementRanking.Attention, 10) { Population = population },
        new SiteVisitShapeQuery(Window(), Visits()) { Population = population },
        new SiteVisitFlowQuery(Window(), Visits(), VisitPosition.Entry, 10) { Population = population },
        PostViews(population),
        PostSeries(TimeGranularity.Day, population),
        AllPages(population),
    ];

    /// <summary>The fifteen, compiled.</summary>
    /// <param name="population">Who to ask about.</param>
    /// <returns>The statements.</returns>
    private static CompiledStatement[] EveryStatementAbout(Population population) =>
        [.. EveryQuestion(population).Select(question => AnalyticsSqlCompiler.Compile(Scope(), question))];

    /// <summary>What the engine was asked when it judged the standard window.</summary>
    private static SessionWindow Judging() =>
        new()
        {
            SiteId = SiteId,
            SiteDomain = "example.com",
            From = From,
            To = To,
            SettledBefore = To,
            UnjudgedUnder = RulesetVersion.Current,
            IdleTimeout = IdleTimeout,
            MaxRequestsPerSession = 1000,
        };

    /// <summary>
    /// One statement of every shape that binds more than a window.
    /// </summary>
    /// <remarks>
    /// Held together so that a property every statement has to have is asserted over all of them
    /// rather than over whichever one happened to be in mind when the assertion was written.
    /// </remarks>
    /// <returns>The statements.</returns>
    private static CompiledStatement[] EveryShapeOfStatement() =>
    [
        Compile(TimeGranularity.Hour, TimeSeriesMetric.Visitors),
        Compile(TimeGranularity.Week, TimeSeriesMetric.PageViews),
        Compile(TimeGranularity.Month, TimeSeriesMetric.Visitors),
        AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Hour, Population.Everybody)),
        AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Week, Population.Everybody)),
        AnalyticsSqlCompiler.Compile(Scope(), PostSeries(TimeGranularity.Month, Population.Everybody)),
        AnalyticsSqlCompiler.Compile(Scope(), new TrafficSeriesQuery(Window(), TimeGranularity.Day)),
        AnalyticsSqlCompiler.Compile(Scope(), new TrafficSeriesQuery(Window(), TimeGranularity.Week)),
        AnalyticsSqlCompiler.Compile(Scope(), new TrafficSeriesQuery(Window(), TimeGranularity.Month)),
        AnalyticsSqlCompiler.Compile(Scope(), Judged(50, 100)),
        AnalyticsSqlCompiler.Compile(Scope(), JudgedByDetail()),
        AnalyticsSqlCompiler.Compile(Scope(), Facets()),
        AnalyticsSqlCompiler.Compile(Scope(), Campaigns()),
        .. EveryQuestionAboutKeptMonths(),
        .. EveryQuestionAboutKeptPosts(),
        .. EveryQuestionAboutKeptPages(),
        .. EveryStatementAbout(Population.People),
    ];

    /// <summary>
    /// Every series cut into buckets of one size, each beside the instant its buckets are cut from:
    /// when a report arrived, for the website's series and one post's, counted from activity, and when
    /// a visit began by its newest verdict, for the series counted from verdicts.
    /// </summary>
    /// <param name="granularity">How wide each bucket is.</param>
    /// <returns>The three statements.</returns>
    private static (CompiledStatement Statement, string CutFrom)[] SeriesCutInto(TimeGranularity granularity) =>
    [
        (Compile(granularity, TimeSeriesMetric.PageViews), ReportArrived),
        (AnalyticsSqlCompiler.Compile(Scope(), PostSeries(granularity, Population.Everybody)), ReportArrived),
        (AnalyticsSqlCompiler.Compile(Scope(), new TrafficSeriesQuery(Window(), granularity)), VisitBegan),
    ];

    /// <summary>Finds what a series names its counted buckets by on the website's calendar.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\s*(?<cut>\S.*) AS calendar_bucket,?$", RegexOptions.Multiline)]
    private static partial Regex CalendarBucket();

    /// <summary>Finds the instant a series puts each of its buckets at.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\s*(?<beginning>\S.*) AS bucket,?$", RegexOptions.Multiline)]
    private static partial Regex NamedBucket();

    /// <summary>
    /// Finds the fill a series is counted with: what it orders and fills by, the bucket it begins
    /// with, the bucket it ends with, how far past that bucket it reaches and the step it takes — and,
    /// once the query the fill closes is done, what the series is ordered by.
    /// </summary>
    /// <remarks>
    /// The fill has to be indented and followed by the close of its query, so a statement that
    /// filled the outermost query would not be found at all.
    /// </remarks>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(
        @"^(?<indent> +)ORDER BY (?<order>.+)\n\k<indent>WITH FILL\n\k<indent>    FROM (?<first>.+)\n\k<indent>    TO (?<last>.+) \+ (?<reach>INTERVAL 1 \w+)\n\k<indent>    STEP (?<step>INTERVAL 1 \w+)\n\)\nORDER BY (?<then>.+)$",
        RegexOptions.Multiline)]
    private static partial Regex Fill();

    /// <summary>Finds every placeholder a statement names.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\{(\w+):")]
    private static partial Regex Placeholder();

    /// <summary>Finds every step a statement names, each written as its name and then its body on the next line.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\s*(\w+) AS\s*\n\s*\(", RegexOptions.Multiline)]
    private static partial Regex NamedStep();

    /// <summary>Finds every place a statement reads the activity behind the verdicts.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\bFROM events\b")]
    private static partial Regex ActivityRead();

    /// <summary>Finds the read of a website's oldest report still held, and of nothing after it.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"FROM events\s+WHERE site_id = \{site_id:UUID\}\s+AND server_ts < fromUnixTimestamp64Milli\(\{to_ms:Int64\}, 'UTC'\)\s+ORDER BY server_ts\s+LIMIT 1\n")]
    private static partial Regex OldestReport();

    /// <summary>
    /// Finds every detail an answer offers.
    /// </summary>
    /// <remarks>
    /// The back-reference is the assertion: a detail is reported under the name of the column it
    /// was read from, so a value can be sorted back into the list it belongs to.
    /// </remarks>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\('(\w+)', \1\)")]
    private static partial Regex OfferedDetail();

    /// <summary>A statement laid out on one line, so a fragment is found wherever a statement nests it.</summary>
    private static string Flattened(string sql) => Whitespace().Replace(sql, " ");

    /// <summary>Finds a run of whitespace.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// A question from outside the vocabulary, built the only way one can be.
    /// </summary>
    /// <param name="Original">An existing question to take the window from.</param>
    private sealed record UntaughtQuery(AnalyticsQuery Original) : AnalyticsQuery(Original);
}
