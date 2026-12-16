using System.Collections.Immutable;
using ClickHouse.Driver;
using ClickHouse.Driver.ADO.Parameters;
using ClickHouse.Driver.Utility;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Domain.Telemetry;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Integration.Tests.Telemetry;

/// <summary>
/// Proves that a screen reading a website's settled days from the rows kept of them answers exactly as it
/// answers working every report out, card by card, for everybody and for people, in any zone.
/// </summary>
/// <remarks>
/// <para>
/// The host every test runs on keeps nothing in the background and reads nothing kept, so its own
/// answers are the ones worked out from the reports. Each test keeps the website's days itself and asks
/// the same questions of a reader that reads them, and the two must agree to the last row.
/// </para>
/// <para>
/// The visits are chosen for the places the two could part: a page the website's server reported and
/// the visitor's browser answered; visits running past midnight in each zone, so a stretch starting at
/// that midnight starts part of the way through one; a report with no visitor key; a reading of a page
/// its visitor was never seen arriving at; an advert's visit; a scraper on a rented network, so people
/// and everybody differ; and visits yesterday and today, which are not kept yet, so every stretch reaching
/// the present is read partly kept and partly worked out.
/// </para>
/// </remarks>
/// <param name="stack">The running stack.</param>
[Collection(SharedStackDefinition.Name)]
public sealed class KeptReadingTests(AnalyticsStackFixture stack)
{
    private const string SearchResults = "https://www.google.co.in/search?q=analytics";

    private const string SearchHost = "www.google.co.in";

    /// <summary>Alibaba's international network, where the programs that read like people were found.</summary>
    private const uint RentedNetwork = 45102;

    private const string Hello = "/posts/hello";

    /// <summary>The posts a website's sitemap lists, as the posts cards ask for them.</summary>
    private static readonly ImmutableArray<string> Posts = ["/posts/hello", "/posts/late"];

    /// <summary>The same reader the host builds, but reading the days kept of every website.</summary>
    private ClickHouseTelemetryQueries Kept => new(
        stack.Services.GetRequiredService<IClickHouseClient>(),
        stack.Services.GetRequiredService<KeepingOrigin>(),
        stack.Services.GetRequiredService<TelemetryReadGate>(),
        stack.Services.GetRequiredService<IOptions<ClassificationOptions>>(),
        Options.Create(new ActivityKeepingOptions { Enabled = true }));

    /// <summary>
    /// Every card that counts a stretch answers alike from kept rows and from reports: over the last thirty
    /// days and the last year, which reach the days not kept yet; over settled days alone, beginning before
    /// the first report; and from a midnight part of the way through a visit.
    /// </summary>
    /// <param name="zone">The website's zone.</param>
    /// <param name="offsetMinutes">How far the zone is from UTC, in minutes, all year round.</param>
    /// <param name="crossedDay">
    /// Which day after the first report begins, in the zone, while a visit is under way.
    /// </param>
    [Theory]
    [InlineData("Etc/UTC", 0, 1)]
    [InlineData("Asia/Kolkata", 330, 2)]
    [InlineData("Pacific/Pitcairn", -480, 2)]
    public async Task Every_Card_Counts_Kept_Days_As_It_Counts_Their_Reports(string zone, int offsetMinutes, int crossedDay)
    {
        var offset = TimeSpan.FromMinutes(offsetMinutes);
        var (site, first) = await VisitedAndKeptAsync(zone);
        var today = DateOnly.FromDateTime(Now.ToOffset(offset).DateTime);
        var crossed = LocalMidnight(first.AddDays(crossedDay), offset);

        TimeRange[] ranges =
        [
            new(LocalMidnight(today.AddDays(-29), offset), Now),
            new(LocalMidnight(today.AddDays(-364), offset), Now),
            new(LocalMidnight(first.AddDays(-1), offset), LocalMidnight(first.AddDays(3), offset)),
            new(crossed, crossed.AddDays(3)),
        ];

        foreach (var population in Enum.GetValues<Population>())
        {
            foreach (var range in ranges)
            {
                await EveryCardAsync(site, range, population);
            }

            await SameAsync(
                reader => reader.GetAllPagesAsync(
                    Scope(site),
                    new AllPagesQuery(Now, Month(first.AddDays(-10), offset), [], 25, 0) { Population = population },
                    Cancellation.Token),
                $"every page, for {population}");
        }

        (await Kept.GetOverviewAsync(Scope(site), new OverviewQuery(ranges[0]) { Population = Population.People }, Cancellation.Token))
            .PageViews.Should().BePositive("people were judged among the visits, so the people's figures are compared too");
    }

    /// <summary>
    /// A settled day is read from its kept rows and not from its reports — a row only the kept day holds is
    /// counted — until a newer record of the day names a way of working it out that is not this build's;
    /// from then it is counted from its reports again.
    /// </summary>
    [Fact]
    public async Task A_Settled_Day_Is_Read_From_Its_Kept_Rows_Unless_Another_Build_Kept_It()
    {
        var (site, first) = await VisitedAndKeptAsync("Etc/UTC");
        var range = new TimeRange(Midnight(first), Midnight(first.AddDays(3)));

        await KeptOnlyAsync(site.Id, first);

        (await PathsAsync(Kept, site, range)).Should().Contain("/kept-only");
        (await PathsAsync(Fresh, site, range)).Should().NotContain("/kept-only");

        await KeptByAnotherBuildAsync(site.Id, first);

        (await PathsAsync(Kept, site, range)).Should().NotContain("/kept-only");
        await EveryCardAsync(site, range, Population.Everybody);
    }

    /// <summary>
    /// A question that read the records of the days just before they were worked out again still finds the
    /// rows it was promised, and counts every report once; one asked afterwards reads the new rows alike.
    /// </summary>
    [Fact]
    public async Task A_Question_Asked_While_Its_Days_Are_Worked_Out_Again_Counts_Every_Report_Once()
    {
        var (site, first) = await VisitedAndKeptAsync("Etc/UTC");
        var question = new OverviewQuery(new TimeRange(Midnight(first.AddDays(-1)), Now));
        var expected = await Fresh.GetOverviewAsync(Scope(site), question, Cancellation.Token);

        var before = AnalyticsSqlCompiler.Compile(Scope(site), question, await CoverageAsync(site.Id));

        await KeptActivity.ForgetAsync(stack, site.Id);
        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        var after = AnalyticsSqlCompiler.Compile(Scope(site), question, await CoverageAsync(site.Id));

        before.Parameters.Should().NotBeEquivalentTo(after.Parameters, "the days were worked out again under new generations");
        (await OverviewAsync(before)).Should().Be(expected);
        (await OverviewAsync(after)).Should().Be(expected);
    }

    /// <summary>
    /// A report deleted from the store is counted nowhere once the next comparison has worked out again
    /// the days that read it.
    /// </summary>
    [Fact]
    public async Task A_Deleted_Report_Is_Counted_Nowhere_Once_Its_Days_Are_Worked_Out_Again()
    {
        var (site, first) = await VisitedAndKeptAsync("Etc/UTC");
        var range = new TimeRange(Midnight(first), Midnight(first.AddDays(3)));

        await stack.Services.GetRequiredService<IClickHouseClient>().ExecuteNonQueryAsync(
            "DELETE FROM events WHERE site_id = {site_id:UUID} AND path = '/feed'",
            TelemetryStore.Bind("site_id", site.Id),
            cancellationToken: Cancellation.Token);
        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        (await PathsAsync(Kept, site, range)).Should().NotContain("/feed");
        await EveryCardAsync(site, range, Population.Everybody);
    }

    private DateTimeOffset Now => stack.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    private TimeSpan Idle => stack.Services.GetRequiredService<IOptions<ClassificationOptions>>().Value.IdleTimeout;

    /// <summary>The host's own reader, which reads nothing kept.</summary>
    private ITelemetryQueries Fresh => stack.Services.GetRequiredService<ITelemetryQueries>();

    /// <summary>
    /// Asks every card that counts a stretch, of both readers, and expects the same answer.
    /// </summary>
    private async Task EveryCardAsync(Site site, TimeRange range, Population population)
    {
        var scope = Scope(site);
        var boundaries = new VisitBoundaries(Idle, Now - Idle);
        var asked = $"{range.From:u} to {range.To:u}, for {population}";
        var cancellation = Cancellation.Token;

        await SameAsync(
            r => r.GetOverviewAsync(scope, new OverviewQuery(range) { Population = population }, cancellation),
            $"the totals from {asked}");
        await SameAsync(
            r => r.GetTimeSeriesAsync(scope, new TimeSeriesQuery(range, TimeGranularity.Day, TimeSeriesMetric.PageViews) { Population = population }, cancellation),
            $"page views by day from {asked}");
        await SameAsync(
            r => r.GetTimeSeriesAsync(scope, new TimeSeriesQuery(range, TimeGranularity.Day, TimeSeriesMetric.Visitors) { Population = population }, cancellation),
            $"visitors by day from {asked}");
        await SameAsync(
            r => r.GetSitePagesAsync(scope, new SitePagesQuery(range, 10) { Population = population }, cancellation),
            $"the pages from {asked}");
        await SameAsync(
            r => r.GetSiteDeviceKindsAsync(scope, new SiteDeviceKindsQuery(range) { Population = population }, cancellation),
            $"the devices from {asked}");
        await SameAsync(
            r => r.GetSiteEngagementAsync(scope, new SiteEngagementQuery(range) { Population = population }, cancellation),
            $"the reading from {asked}");
        await SameAsync(
            r => r.GetSiteVisitShapeAsync(scope, new SiteVisitShapeQuery(range, boundaries) { Population = population }, cancellation),
            $"the visits from {asked}");
        await SameAsync(
            r => r.GetSiteSourceCrawlersAsync(scope, new SiteSourceCrawlersQuery(range, site.Domain), cancellation),
            $"the crawlers from {asked}");
        await SameAsync(
            r => r.GetSiteCampaignsAsync(scope, new SiteCampaignsQuery(range, Idle, 10), cancellation),
            $"the campaigns from {asked}");
        await SameAsync(
            r => r.GetPostViewsAsync(scope, new PostViewsQuery(range, Posts) { Population = population }, cancellation),
            $"the posts from {asked}");
        await SameAsync(
            r => r.GetPostSeriesAsync(scope, new PostSeriesQuery(range, TimeGranularity.Day, Posts) { Population = population }, cancellation),
            $"the posts by day from {asked}");

        if (range.Duration <= TimeSpan.FromDays(7))
        {
            await SameAsync(
                r => r.GetTimeSeriesAsync(scope, new TimeSeriesQuery(range, TimeGranularity.Hour, TimeSeriesMetric.PageViews) { Population = population }, cancellation),
                $"page views by hour from {asked}");
        }

        foreach (var grouping in Enum.GetValues<LocationGrouping>())
        {
            await SameAsync(
                r => r.GetSiteLocationsAsync(scope, new SiteLocationsQuery(range, grouping, 10) { Population = population }, cancellation),
                $"the places by {grouping} from {asked}");
        }

        foreach (var grouping in (SourceGrouping[])[SourceGrouping.Kind, SourceGrouping.Site])
        {
            await SameAsync(
                r => r.GetSiteSourcesAsync(scope, new SiteSourcesQuery(range, grouping, site.Domain, 10) { Population = population }, cancellation),
                $"the sources by {grouping} from {asked}");
        }

        await SameAsync(
            r => r.GetSiteSourcesAsync(scope, new SiteSourcesQuery(range, SourceGrouping.Address, site.Domain, 10, within: "Google") { Population = population }, cancellation),
            $"Google's addresses from {asked}");

        foreach (var grouping in Enum.GetValues<SoftwareGrouping>())
        {
            await SameAsync(
                r => r.GetSiteSoftwareAsync(scope, new SiteSoftwareQuery(range, grouping, 10) { Population = population }, cancellation),
                $"the software by {grouping} from {asked}");
        }

        foreach (var ranking in Enum.GetValues<EngagementRanking>())
        {
            await SameAsync(
                r => r.GetSitePageEngagementAsync(scope, new SitePageEngagementQuery(range, ranking, 10) { Population = population }, cancellation),
                $"the pages by {ranking} from {asked}");
        }

        foreach (var position in Enum.GetValues<VisitPosition>())
        {
            await SameAsync(
                r => r.GetSiteVisitFlowAsync(scope, new SiteVisitFlowQuery(range, boundaries, position, 10) { Population = population }, cancellation),
                $"the {position} pages from {asked}");
        }
    }

    /// <summary>Asks one question of both readers, and expects the same answer, in the same order.</summary>
    private async Task SameAsync<T>(Func<ITelemetryQueries, Task<T>> ask, string asked)
    {
        var fromKept = await ask(Kept);
        var worked = await ask(Fresh);

        fromKept.Should().BeEquivalentTo(worked, options => options.WithStrictOrdering(), "{0} reads alike from kept rows and from the reports", asked);
    }

    /// <summary>
    /// A new website in the zone, its visits written and judged, and its settled days kept, as the
    /// background work would leave them.
    /// </summary>
    /// <returns>The website and the UTC day of its first report.</returns>
    private async Task<(Site Site, DateOnly First)> VisitedAndKeptAsync(string zone)
    {
        var site = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com", timeZoneId: zone);
        var first = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-6);

        await DescribedTraffic.WriteAsync(stack, [.. Visits(site.Id, first), .. Reading(site.Id, "yesterday", Now.AddDays(-1)), .. Reading(site.Id, "lately", Now.AddHours(-3))]);
        await JudgeAsync(site, Midnight(first.AddDays(-1)));
        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        DateOnly[] compared = [first, first.AddDays(1), first.AddDays(2), first.AddDays(3)];

        (await KeptActivity.RecordsAsync(stack, site.Id)).Select(record => record.Day)
            .Should().Contain(compared, "the days compared are kept");

        return (site, first);
    }

    /// <summary>Judges everything the website recorded, however many runs that takes.</summary>
    private async Task JudgeAsync(Site site, DateTimeOffset addedAt)
    {
        await using var scope = stack.Services.CreateAsyncScope();

        var classifier = scope.ServiceProvider.GetRequiredService<SessionClassifier>();
        var registration = new SiteRegistration(site.Id, site.Domain, addedAt, site.TimeZoneId);
        DateTimeOffset? reached = null;

        for (var run = 0; run < 10; run++)
        {
            var outcome = await classifier.CatchUpAsync(registration, Cancellation.Token);

            if (outcome.ResumeFrom == reached)
            {
                return;
            }

            reached = outcome.ResumeFrom;
        }
    }

    /// <summary>
    /// The visits around the first report's day: a reader whose first page the website's server reported
    /// and their browser answered; a scraper on a rented network; readers past midnight in UTC, in Kolkata
    /// and in Pitcairn; a page with no visitor key; a reading of a page nobody was seen arriving at; and an
    /// advert's reader.
    /// </summary>
    private static RawEvent[] Visits(Guid siteId, DateOnly first)
    {
        var day = Midnight(first);
        var morning = day.AddHours(9);

        return
        [
            Page(siteId, "as-the-server-saw-them", morning.AddMinutes(2).AddSeconds(-1), Hello) with
            {
                Surface = IngestSurface.NextJsMiddleware,
                CorrelationId = "delivery-1",
                StatusCode = 200,
                ViewportWidth = null,
            },
            .. Reading(siteId, "morning", morning, correlationId: "delivery-1"),
            .. Reading(siteId, "scraper", day.AddHours(10)).Select(report =>
                report with { Referrer = null, ReferrerDomain = null, AutonomousSystem = RentedNetwork }),
            .. Reading(siteId, "night", day.AddHours(23).AddMinutes(50)),
            .. Reading(siteId, "evening", day.AddDays(1).AddHours(18).AddMinutes(20)),
            .. Reading(siteId, "early", day.AddDays(2).AddHours(7).AddMinutes(50)),
            Page(siteId, string.Empty, day.AddDays(1).AddHours(15), "/feed"),
            Read(siteId, "stray", day.AddDays(1).AddHours(12), Hello),
            .. Reading(siteId, "advert", day.AddDays(3).AddHours(11)).Select((report, index) => index == 0
                ? report with { Campaign = new Campaign { Source = "google", Medium = "cpc", Name = "winter-sale" } }
                : report),
        ];
    }

    /// <summary>
    /// A visit of sixteen minutes that reads like a person's: arrives from a search engine, opens a post,
    /// presses a control on it and says how the reading went.
    /// </summary>
    private static RawEvent[] Reading(Guid siteId, string visitor, DateTimeOffset at, string? correlationId = null) =>
    [
        Page(siteId, visitor, at, "/") with { Referrer = SearchResults, ReferrerDomain = SearchHost },
        Page(siteId, visitor, at.AddMinutes(2), Hello) with { CorrelationId = correlationId },
        Page(siteId, visitor, at.AddMinutes(13), Hello) with
        {
            Kind = EventKind.Action,
            ActionControl = ControlKind.Button,
            ActionLabel = "Subscribe",
        },
        Read(siteId, visitor, at.AddMinutes(16), Hello),
    ];

    private static RawEvent Page(Guid siteId, string visitor, DateTimeOffset at, string path) =>
        DescribedTraffic.Placed(
            new RawEvent
            {
                EventId = Guid.CreateVersion7(at),
                SiteId = siteId,
                Kind = EventKind.PageView,
                Surface = IngestSurface.BrowserTracker,
                ServerTimestamp = at,
                VisitorKey = visitor,
                Host = "example.com",
                Path = path,
                Language = "en-GB",
                ViewportWidth = 1440,
            });

    private static RawEvent Read(Guid siteId, string visitor, DateTimeOffset at, string path) =>
        Page(siteId, visitor, at, path) with
        {
            Kind = EventKind.Exit,
            EngagedMs = 30_000,
            ScrollDepthPercent = 70,
            HadPointerInteraction = true,
            HadKeyboardInteraction = false,
            DeclaredWebDriver = false,
        };

    /// <summary>
    /// Adds to a kept day a row of a page nothing reported, under the generation a reader takes.
    /// </summary>
    /// <returns>How many rows the store says were written.</returns>
    private Task<int> KeptOnlyAsync(Guid siteId, DateOnly day) =>
        Client.ExecuteNonQueryAsync(
            """
            INSERT INTO reconciled_events
            SELECT * REPLACE ('/kept-only' AS path, generateUUIDv7() AS event_id)
            FROM reconciled_events
            WHERE site_id = {site_id:UUID}
              AND owned_day = {day:Date}
              AND kind = 'PageView'
              AND (owned_day, generation) IN
              (
                  SELECT day, argMax(generation, (kept_at, generation))
                  FROM reconciled_days
                  WHERE site_id = {site_id:UUID}
                  GROUP BY day
              )
            LIMIT 1
            """,
            Bound(siteId, day),
            cancellationToken: Cancellation.Token);

    /// <summary>
    /// Records a day as kept, a moment later, by a build that works days out another way.
    /// </summary>
    /// <returns>How many rows the store says were written.</returns>
    private Task<int> KeptByAnotherBuildAsync(Guid siteId, DateOnly day) =>
        Client.ExecuteNonQueryAsync(
            """
            INSERT INTO reconciled_days
            SELECT * REPLACE ('another-build' AS fingerprint, kept_at + INTERVAL 1 SECOND AS kept_at)
            FROM reconciled_days
            WHERE site_id = {site_id:UUID}
              AND day = {day:Date}
            ORDER BY kept_at DESC
            LIMIT 1
            """,
            Bound(siteId, day),
            cancellationToken: Cancellation.Token);

    /// <summary>Which days a screen reads kept, as the store records them now.</summary>
    private async Task<KeptCoverage> CoverageAsync(Guid siteId)
    {
        var fingerprint = KeptActivity.Fingerprint(stack);
        var records = await KeptActivity.RecordsAsync(stack, siteId);
        var firstReport = await TelemetryStore.ScalarAsync<DateTime>(
            Client,
            "SELECT toDate(min(server_ts)) FROM events WHERE site_id = {site_id:UUID}",
            TelemetryStore.Bind("site_id", siteId));

        return new KeptCoverage(
            records.Where(record => record.Fingerprint == fingerprint).ToDictionary(record => record.Day, record => record.Generation),
            DateOnly.FromDateTime(firstReport));
    }

    /// <summary>Runs an overview statement as compiled, beside the reader that would run it.</summary>
    private async Task<OverviewResult> OverviewAsync(CompiledStatement statement)
    {
        var parameters = new ClickHouseParameterCollection();

        foreach (var parameter in statement.Parameters)
        {
            parameters.AddParameter(parameter.Name, parameter.Value);
        }

        var row = (await TelemetryStore.RowsAsync(Client, statement.Sql, parameters)).Single();

        return new OverviewResult((long)row["page_views"]!, (long)row["visitors"]!, (long)row["events"]!);
    }

    private static async Task<string[]> PathsAsync(ITelemetryQueries reader, Site site, TimeRange range)
    {
        var pages = await reader.GetSitePagesAsync(Scope(site), new SitePagesQuery(range, 100), Cancellation.Token);

        return [.. pages.Pages.Select(row => row.Path)];
    }

    private IClickHouseClient Client => stack.Services.GetRequiredService<IClickHouseClient>();

    private static ClickHouseParameterCollection Bound(Guid siteId, DateOnly day)
    {
        var parameters = TelemetryStore.Bind("site_id", siteId);
        parameters.AddParameter("day", day.ToDateTime(TimeOnly.MinValue));

        return parameters;
    }

    private static TenantScope Scope(Site site) =>
        new(site.Id, site.OrganizationId, SiteRole.Viewer, site.TimeZoneId, site.CreatedAt);

    /// <summary>The month views begin to be counted from the reports in, as the record of a website names it.</summary>
    private static RecordedMonth Month(DateOnly day, TimeSpan offset)
    {
        var month = new DateOnly(day.Year, day.Month, 1);

        return new RecordedMonth(
            month,
            LocalMidnight(month, offset),
            LocalMidnight(new DateOnly(day.Year, 1, 1), offset),
            LocalMidnight(month.AddMonths(1), offset),
            Kept: null);
    }

    private static DateTimeOffset Midnight(DateOnly day) => LocalMidnight(day, TimeSpan.Zero);

    private static DateTimeOffset LocalMidnight(DateOnly day, TimeSpan offset) => new(day.ToDateTime(TimeOnly.MinValue), offset);
}
