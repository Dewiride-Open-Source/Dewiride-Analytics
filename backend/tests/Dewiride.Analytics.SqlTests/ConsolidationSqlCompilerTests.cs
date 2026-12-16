using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Consolidation;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Testing;

namespace Dewiride.Analytics.SqlTests;

/// <summary>
/// Approves the statements that count a website's finished months for keeping.
/// </summary>
/// <remarks>
/// A kept month is the only record of its month once its reports go, so a change to how it is
/// counted is a change to every month counted afterwards and to none of the months already frozen.
/// The approved statements make the change visible; the version of the arithmetic, held to their
/// text below, makes sure the months still held are counted again by it.
/// </remarks>
public sealed partial class ConsolidationSqlCompilerTests
{
    private const string Zone = "Asia/Kolkata";

    private static readonly Guid SiteId = Guid.Parse("0197c0de-0000-7000-8000-000000000001");
    private static readonly Guid OrganizationId = Guid.Parse("0197c0de-0000-7000-8000-0000000000ff");

    /// <summary>May 2026 where the website is: from midnight on the first in Kolkata to midnight on the first of June.</summary>
    private static readonly MonthToCount May = new(
        SiteId,
        Zone,
        new DateOnly(2026, 5, 1),
        new TimeRange(
            new DateTimeOffset(2026, 4, 30, 18, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 5, 31, 18, 30, 0, TimeSpan.Zero)));

    /// <summary>The moment the calendar is read at: the middle of June.</summary>
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);

    /// <summary>
    /// What the arithmetic of each version reads as, by the SHA-256 of the statements that count.
    /// </summary>
    /// <remarks>
    /// When the test below fails, how a month is counted has changed — most likely through a
    /// fragment these statements share with the dashboard's own. Raise
    /// <see cref="CountingRules.Current"/> and add the new version's entry here, so the months still
    /// held are counted again by the new arithmetic rather than freezing with the old. The earlier
    /// entries stay, as the record of what each version counted with. A version raised for a figure
    /// read from statements that did not change — version 3, which keeps each month's best hour from
    /// the hourly cut the count already made (ADR 0079) — shares the fingerprint of the one before it.
    /// </remarks>
    private static readonly Dictionary<int, string> ArithmeticOf = new()
    {
        [1] = "2c66959a2fac04ae5e9a15dca73075c14b3c4406d3fa2cd793c00cf2ad74c9e6",
        [2] = "ca7d306dad33e52da4eb8775b6f297b739733600780a06ee8743b452ad06777b",
        [3] = "ca7d306dad33e52da4eb8775b6f297b739733600780a06ee8743b452ad06777b",
        [4] = "8a2c551362bb765a7841c5ac70d7d5c726366b122776eb7823196513ce788c78",
        [5] = "f17f1d2bc5b8ee58f489041baf4dc798eb293e0b9fe3214c37b75c3007006a5f",
    };

    /// <summary>
    /// What the arithmetic of each version of a month's posts reads as, on the terms of
    /// <see cref="ArithmeticOf"/>: raise <see cref="CountingRules.Posts"/> and add its entry here when the
    /// test below fails.
    /// </summary>
    private static readonly Dictionary<int, string> ArithmeticOfPosts = new()
    {
        [1] = "ed0ddf2ceb6a556ce87e0e5c263feda81af0b8f267e9b97cedf492b95bba46db",
        [2] = "e5af8eae2fb2c40baae2448bf894392d885de75b944862697c6efc59f9f9793c",
        [3] = "d5332ed3a46779ae9457a70edf5bc06fa032cb1e6faa4975a4f242ceeaef5db0",
    };

    /// <summary>
    /// What the arithmetic of each version of a month's busiest pages reads as, on the terms of
    /// <see cref="ArithmeticOf"/>: raise <see cref="CountingRules.Pages"/> and add its entry here when the
    /// test below fails — which a change to how many pages a month keeps makes it do too.
    /// </summary>
    private static readonly Dictionary<int, string> ArithmeticOfPages = new()
    {
        [1] = "fe3e8bb45b90852db51018feb184cf9fa6f567c054b58c87c794fa302d436fdb",
        [2] = "1804f8e000e0e02ad326ce70aa3be0ef94f846d3e89c9f5abb7c048c34c26b52",
    };

    /// <summary>Two of a website's posts, as the collector stores their paths.</summary>
    private static readonly string[] Posts = ["/posts/a-first-post/", "/posts/another/"];

    [Fact]
    public void Month_Calendar()
    {
        var statement = ConsolidationSqlCompiler.CompileSurvey(SiteId, Zone, Now);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Month_Count()
    {
        var statement = ConsolidationSqlCompiler.CompileCount(May, Population.Everybody);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Month_Count_Of_People()
    {
        var statement = ConsolidationSqlCompiler.CompileCount(May, Population.People);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Month_Verdicts()
    {
        var statement = ConsolidationSqlCompiler.CompileVerdicts(May);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Count()
    {
        var statement = ConsolidationSqlCompiler.CompilePostCount(May, Population.Everybody);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Post_Count_Of_People()
    {
        var statement = ConsolidationSqlCompiler.CompilePostCount(May, Population.People);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Post_Month_Descriptions()
    {
        var statement = ConsolidationSqlCompiler.CompilePostSurvey(SiteId);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Page_Count()
    {
        var statement = ConsolidationSqlCompiler.CompilePageCount(May);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Kept_Page_Month_Descriptions()
    {
        var statement = ConsolidationSqlCompiler.CompilePageSurvey(SiteId);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A month's pages are counted by the arithmetic of the list of pages for each population, in one
    /// statement: the same reports, settled and kept as the list of pages of people keeps them, and the
    /// pages delivered at each path counted from them as the list counts them — everybody's from the
    /// reports with identity settled, and the people's from the reports the verdicts on people cover.
    /// </summary>
    [Fact]
    public void A_Months_Pages_Are_Counted_By_The_Arithmetic_Of_The_List_Of_Pages()
    {
        var counted = Flattened(ConsolidationSqlCompiler.CompilePageCount(May).Sql);
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(May.Window, 10));
        var pagesOfPeople = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(May.Window, 10) { Population = Population.People });

        ConsolidationSqlCompiler.CompilePageCount(May).Sql.Should().StartWith(Selection(pagesOfPeople.Sql));
        counted.Should().Contain(Delivered(pages.Sql));

        foreach (var population in Enum.GetValues<Population>())
        {
            counted.Should().Contain(EachVisitorAtEachPath(ConsolidationSqlCompiler.CompilePostCount(May, population).Sql));
        }
    }

    /// <summary>
    /// A month keeps, of the paths at least two visitors were delivered a page at and no longer than the
    /// bound, the busiest for everybody and the busiest of those a person was delivered a page at — each
    /// gathered with the totals, holding no more than it keeps, rather than by numbering every path — and
    /// counts every other path only in what the paths it did not keep add up to.
    /// </summary>
    [Fact]
    public void A_Months_Pages_Keep_The_Busiest_For_Everybody_And_For_People_And_No_Path_Longer_Than_The_Bound()
    {
        var sql = ConsolidationSqlCompiler.CompilePageCount(May).Sql;
        var ranked = sql[sql.IndexOf("\nSELECT", StringComparison.Ordinal)..];

        sql.Should().Contain("toInt64(countIf(visitor_key != '' AND delivered > 0)) AS visitors");
        sql.Should().Contain(
            $"lengthUTF8(path) <= {KeptPages.LongestPath} AND visitors >= {KeptPages.FewestVisitors} AS keepable");
        sql.Should().Contain(
            $"groupArraySortedIf({KeptPages.MostPerPopulation})((-page_views, path, people_views), keepable) AS busiest");
        sql.Should().Contain(
            $"groupArraySortedIf({KeptPages.MostPerPopulation})((-people_views, path, page_views), keepable AND people_views > 0) AS busiest_for_people");
        sql.Should().Contain("toInt64(counted_paths - length(kept)) AS left_out_paths");
        sql.Should().Contain("toInt64(counted_page_views - arraySum(page_views)) AS left_out_page_views");
        sql.Should().Contain("toInt64(counted_people_views - arraySum(people_page_views)) AS left_out_people_page_views");
        ranked.Should().NotContain("OVER");
        ranked.Should().NotContain(" IN (");
    }

    /// <summary>
    /// A month's posts are counted by the statement the dashboard counts the same posts' views by, and
    /// both are the list of pages for the same stretch: the same reports, settled and kept the same way,
    /// and the same pages delivered counted from them, path by path.
    /// </summary>
    /// <param name="population">Who the posts are counted for.</param>
    [Theory]
    [InlineData(Population.Everybody)]
    [InlineData(Population.People)]
    public void A_Months_Posts_Are_Counted_By_The_Arithmetic_Of_The_List_Of_Pages(Population population)
    {
        var counted = ConsolidationSqlCompiler.CompilePostCount(May, population);
        var viewed = AnalyticsSqlCompiler.Compile(Scope(), new PostViewsQuery(May.Window, [.. Posts]) { Population = population });
        var pages = AnalyticsSqlCompiler.Compile(Scope(), new SitePagesQuery(May.Window, 10) { Population = population });

        Selection(counted.Sql).Should().Be(Selection(pages.Sql));
        Flattened(counted.Sql).Should().Contain(Delivered(pages.Sql));
        counted.Sql.Should().StartWith(viewed.Sql);
    }

    /// <summary>
    /// A kept month is the overview of that month, read by the same selection: the same reports,
    /// the same settling of who each was about, the same people kept by the same verdicts, and the
    /// same pages delivered and daily visitors counted from them. Two derivations of one figure
    /// would agree until they did not, and the kept one would then be wrong for ever.
    /// </summary>
    /// <param name="population">Who the month is counted for.</param>
    [Theory]
    [InlineData(Population.Everybody)]
    [InlineData(Population.People)]
    public void A_Month_Is_Counted_By_The_Dashboards_Arithmetic(Population population)
    {
        var counted = ConsolidationSqlCompiler.CompileCount(May, population);
        var overview = AnalyticsSqlCompiler.Compile(Scope(), new OverviewQuery(May.Window) { Population = population });

        var visitors = VisitorsColumn().Match(overview.Sql).Groups["expression"].Value;

        Selection(counted.Sql).Should().Be(Selection(overview.Sql));
        Flattened(counted.Sql).Should().Contain(Delivered(overview.Sql));
        visitors.Should().NotBeNullOrEmpty();
        counted.Sql.Should().Contain($"{visitors} AS visitors");
    }

    /// <summary>
    /// A kept month's busiest day and weekdays are its daily series, and its hours its hourly
    /// series: each cut exactly where the dashboard's series cuts the same day or hour.
    /// </summary>
    [Fact]
    public void A_Months_Days_And_Hours_Are_Cut_Where_The_Dashboards_Series_Cut_Them()
    {
        var counted = ConsolidationSqlCompiler.CompileCount(May, Population.Everybody);

        counted.Sql.Should().Contain($"{SeriesCut(TimeGranularity.Day)} AS calendar_day");
        counted.Sql.Should().Contain($"{SeriesCut(TimeGranularity.Hour)} AS calendar_hour");
        counted.Sql.Should().Contain("GROUP BY calendar_day, visitor_key, path");
        counted.Sql.Should().Contain("GROUP BY calendar_hour, visitor_key, path");
    }

    /// <summary>
    /// Counting runs beside the screens people are reading, which matter more than how soon a month
    /// is kept: every counting statement asks the store for one thread and for ten minutes at most.
    /// </summary>
    [Fact]
    public void Counting_A_Month_Takes_One_Thread_And_Ten_Minutes_At_Most()
    {
        foreach (var statement in EveryCountingStatement())
        {
            statement.Sql.TrimEnd().Should().EndWith("SETTINGS max_threads = 1, max_execution_time = 600");
        }
    }

    /// <summary>
    /// A statement and its values are written apart and have to meet exactly: a placeholder with
    /// nothing bound is refused by the store, and a value bound to nothing is a narrowing that
    /// silently does nothing.
    /// </summary>
    [Fact]
    public void Every_Placeholder_In_A_Counting_Statement_Has_A_Bound_Value()
    {
        foreach (var statement in EveryCountingStatement().Concat(EverySurvey()))
        {
            var named = Placeholder().Matches(statement.Sql)
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal);

            named.Should().BeEquivalentTo(statement.Parameters.Select(parameter => parameter.Name));
        }
    }

    /// <summary>
    /// The website and the month come from the control plane and the store, never from a request,
    /// and none of them is ever text in a statement.
    /// </summary>
    [Fact]
    public void No_Value_Appears_In_A_Counting_Statement()
    {
        foreach (var statement in EveryCountingStatement().Concat(EverySurvey()))
        {
            statement.Sql.Should().NotContain(SiteId.ToString());
            statement.Sql.Should().NotContain(Zone);
        }
    }

    [Fact]
    public void Counting_Refuses_A_Missing_Month()
    {
        var count = () => ConsolidationSqlCompiler.CompileCount(null!, Population.Everybody);
        var verdicts = () => ConsolidationSqlCompiler.CompileVerdicts(null!);
        var survey = () => ConsolidationSqlCompiler.CompileSurvey(SiteId, " ", Now);
        var posts = () => ConsolidationSqlCompiler.CompilePostCount(null!, Population.Everybody);
        var pages = () => ConsolidationSqlCompiler.CompilePageCount(null!);

        count.Should().Throw<ArgumentNullException>();
        verdicts.Should().Throw<ArgumentNullException>();
        survey.Should().Throw<ArgumentException>();
        posts.Should().Throw<ArgumentNullException>();
        pages.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    /// The statements that count share their fragments with the dashboard's own, so a change made
    /// for the dashboard changes how a month is counted too. Holding the version of the arithmetic to
    /// their text is what turns that into a failing build until the version is raised — and raising
    /// it is what has the months still held counted again, rather than freezing with arithmetic the
    /// rest of the product no longer uses.
    /// </summary>
    [Fact]
    public void The_Version_Of_The_Arithmetic_Moves_With_The_Statements_That_Count()
    {
        ArithmeticOf.Should().ContainKey(CountingRules.Current);
        Fingerprint(MonthCountingStatements()).Should().Be(
            ArithmeticOf[CountingRules.Current],
            "the statements that count a month changed, so raise CountingRules.Current and record the new fingerprint");
    }

    /// <summary>
    /// The posts of a month are held to a version of their own, on the same terms: a change to the
    /// arithmetic they share with the list of pages fails until <see cref="CountingRules.Posts"/> is
    /// raised, which has the months of posts still held counted again — and none of the months' totals.
    /// </summary>
    [Fact]
    public void The_Version_Of_The_Posts_Arithmetic_Moves_With_The_Statements_That_Count_Them()
    {
        ArithmeticOfPosts.Should().ContainKey(CountingRules.Posts);
        Fingerprint(PostCountingStatements()).Should().Be(
            ArithmeticOfPosts[CountingRules.Posts],
            "the statements that count a month's posts changed, so raise CountingRules.Posts and record the new fingerprint");
    }

    /// <summary>
    /// The busiest pages of a month are held to a version of their own, on the same terms: a change to the
    /// arithmetic they share with the list of pages, or to how many pages a month keeps, fails until
    /// <see cref="CountingRules.Pages"/> is raised, which has the months of pages still held counted again —
    /// and none of the months' totals or posts.
    /// </summary>
    [Fact]
    public void The_Version_Of_The_Pages_Arithmetic_Moves_With_The_Statements_That_Count_Them()
    {
        ArithmeticOfPages.Should().ContainKey(CountingRules.Pages);
        Fingerprint(PageCountingStatements()).Should().Be(
            ArithmeticOfPages[CountingRules.Pages],
            "the statement that counts a month's pages changed, so raise CountingRules.Pages and record the new fingerprint");
    }

    /// <summary>
    /// The fingerprint of the arithmetic: a hash of the text of every statement that counts a month,
    /// or its posts, with line endings as the repository keeps them.
    /// </summary>
    private static string Fingerprint(CompiledStatement[] statements)
    {
        var text = string.Join("\n--\n", statements.Select(statement => statement.Sql))
            .Replace("\r\n", "\n", StringComparison.Ordinal);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static CompiledStatement[] MonthCountingStatements() =>
    [
        ConsolidationSqlCompiler.CompileCount(May, Population.Everybody),
        ConsolidationSqlCompiler.CompileCount(May, Population.People),
        ConsolidationSqlCompiler.CompileVerdicts(May),
    ];

    private static CompiledStatement[] PostCountingStatements() =>
    [
        ConsolidationSqlCompiler.CompilePostCount(May, Population.Everybody),
        ConsolidationSqlCompiler.CompilePostCount(May, Population.People),
    ];

    private static CompiledStatement[] PageCountingStatements() => [ConsolidationSqlCompiler.CompilePageCount(May)];

    private static CompiledStatement[] EveryCountingStatement() =>
        [.. MonthCountingStatements(), .. PostCountingStatements(), .. PageCountingStatements()];

    private static CompiledStatement[] EverySurvey() =>
    [
        ConsolidationSqlCompiler.CompileSurvey(SiteId, Zone, Now),
        ConsolidationSqlCompiler.CompilePostSurvey(SiteId),
        ConsolidationSqlCompiler.CompilePageSurvey(SiteId),
    ];

    /// <summary>Everything a statement reads before its own selection: the reports, settled and kept.</summary>
    private static string Selection(string sql) => sql[..sql.IndexOf("\nSELECT", StringComparison.Ordinal)];

    /// <summary>
    /// The grouping of a statement that counts the pages delivered to each visitor at each path, laid out
    /// on one line.
    /// </summary>
    private static string EachVisitorAtEachPath(string sql)
    {
        var flattened = Flattened(sql);
        var start = flattened.IndexOf("SELECT path, visitor_key,", StringComparison.Ordinal);
        var end = flattened.IndexOf("GROUP BY path, visitor_key", start, StringComparison.Ordinal)
            + "GROUP BY path, visitor_key".Length;

        return flattened[start..end];
    }

    /// <summary>The pages-delivered expression of the overview, laid out on one line.</summary>
    private static string Delivered(string sql)
    {
        var flattened = Flattened(sql);
        var start = flattened.IndexOf("greatest( countIf(kind = 'PageView'", StringComparison.Ordinal);
        var end = flattened.IndexOf("AS page_views", start, StringComparison.Ordinal) + "AS page_views".Length;

        return flattened[start..end];
    }

    private static string Flattened(string sql) => Whitespace().Replace(sql, " ");

    /// <summary>What the dashboard's series of reports names its buckets of one size by.</summary>
    private static string SeriesCut(TimeGranularity granularity)
    {
        var series = AnalyticsSqlCompiler.Compile(
            Scope(),
            new TimeSeriesQuery(May.Window, granularity, TimeSeriesMetric.PageViews));

        return CalendarBucket().Match(series.Sql).Groups["cut"].Value;
    }

    private static TenantScope Scope() => new(SiteId, OrganizationId, SiteRole.Viewer, Zone, DateTimeOffset.UnixEpoch);

    /// <summary>Finds every placeholder a statement names.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\{(\w+):")]
    private static partial Regex Placeholder();

    /// <summary>Finds what a series names its counted buckets by on the website's calendar.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\s*(?<cut>\S.*) AS calendar_bucket,?$", RegexOptions.Multiline)]
    private static partial Regex CalendarBucket();

    /// <summary>Finds what the overview counts its visitors by.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\s*(?<expression>\S.*) AS visitors,?$", RegexOptions.Multiline)]
    private static partial Regex VisitorsColumn();

    /// <summary>Finds a run of whitespace.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
