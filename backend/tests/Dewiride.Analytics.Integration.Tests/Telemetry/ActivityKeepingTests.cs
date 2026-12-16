using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Domain.Telemetry;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Dewiride.Analytics.Integration.Tests.Telemetry;

/// <summary>
/// Proves that a website's days are kept worked out exactly as a screen works them out from their
/// reports, every report once, and that what is kept follows the reports when they change.
/// </summary>
/// <remarks>
/// <para>
/// Each test writes a few visits around one UTC day five days back — long enough ago that every visit
/// touching it is over, whenever the suite runs — and runs the rounds the background work would.
/// </para>
/// <para>
/// The visits are chosen for the places a day's working-out could go wrong: a page a website's server
/// reported and the visitor's browser answered, which is one visitor once its identity is settled; a
/// visit that runs past midnight into the next day, which belongs to the day it began; a report with no
/// visitor key; and a reading of a page its visitor was never seen arriving at, which belongs to no
/// visit.
/// </para>
/// </remarks>
/// <param name="stack">The running stack.</param>
[Collection(SharedStackDefinition.Name)]
public sealed class ActivityKeepingTests(AnalyticsStackFixture stack)
{
    private const string Domain = "example.com";

    [Fact]
    public async Task Every_Report_Is_Kept_Once_With_Whose_It_Was_And_The_Visit_It_Belongs_To()
    {
        var (site, day, written) = await VisitedAsync();

        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        var rows = await KeptActivity.RowsAsync(stack, site.Id);

        rows.Select(row => (Guid)row["event_id"]!).Should().BeEquivalentTo(written.Select(report => report.EventId));

        var delivered = rows.Single(row => (string)row["surface"]! == nameof(IngestSurface.NextJsMiddleware));
        delivered["visitor_key"].Should().Be("reader", "the browser that answered the page's name settles whose it was");
        Instant(delivered["visit_started_at"]).Should().Be(Morning(day));

        rows.Where(row => (string)row["visitor_key"]! == "reader" && (string)row["path"]! == "/posts/hello")
            .Count(row => (bool)row["opens_page"]!)
            .Should().Be(1, "the page the server delivered and the browser showed was opened once");

        var pastMidnight = rows.Single(row => (string)row["path"]! == "/posts/late");
        Day(pastMidnight["owned_day"]).Should().Be(day, "a visit belongs to the day it began");
        Instant(pastMidnight["visit_started_at"]).Should().Be(LateEvening(day));

        var keyless = rows.Single(row => (string)row["visitor_key"]! == string.Empty);
        keyless["visit_started_at"].Should().BeNull();
        Day(keyless["owned_day"]).Should().Be(day);

        var stray = rows.Single(row => (string)row["visitor_key"]! == "stray");
        stray["visit_started_at"].Should().BeNull("a reading of a page nobody was seen arriving at opens no visit");
        Day(stray["owned_day"]).Should().Be(day);
    }

    /// <summary>
    /// Every settled day from the first report on is recorded, quiet ones included, each with the tally
    /// of exactly the reports its own working-out reads: a whole visit and half an hour either side of it.
    /// </summary>
    [Fact]
    public async Task Every_Settled_Day_From_The_First_Report_Is_Recorded_With_The_Reports_It_Was_Worked_Out_From()
    {
        var (site, day, written) = await VisitedAsync();
        var now = Now;

        await KeptActivity.CatchUpAsync(stack, site, verify: true, new FakeTimeProvider(now));

        var records = await KeptActivity.RecordsAsync(stack, site.Id);
        var everything = (ulong)written.Length;

        records[0].Day.Should().Be(day);
        records.Select(record => record.Day).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        records.Should().HaveCount(DaysToKeep.LastSettled(now, Idle).DayNumber - day.DayNumber + 1);
        records.Should().OnlyContain(record => record.Fingerprint == KeptActivity.Fingerprint(stack));
        records[0].Tally.Reports.Should().Be(everything);
        records[1].Tally.Reports.Should().Be(everything);
        records[2].Tally.Reports.Should().Be(2, "two days on, the reading reaches back to half an hour before midnight, which holds both pages of the visit that ran past it");
    }

    /// <summary>
    /// What a screen counts from kept rows is what it counts from the reports, for a stretch no visit
    /// crosses the edges of.
    /// </summary>
    [Fact]
    public async Task Kept_Rows_Count_As_The_Overview_Counts_The_Reports()
    {
        var (site, day, written) = await VisitedAsync();
        var from = Midnight(day);
        var to = Midnight(day.AddDays(2));

        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        var kept = await KeptActivity.OverviewAsync(stack, site.Id, from, to);

        kept.Should().Be(await CountedAsync(site.Id, from, to));
        kept.Should().Be((5L, 2L, (long)written.Length));
    }

    /// <summary>
    /// A report stored twice — which nothing writes, but nothing in the store forbids — is kept twice,
    /// because every screen counts it twice, and never more often however its two readings are matched.
    /// </summary>
    [Fact]
    public async Task A_Report_Stored_Twice_Is_Kept_Twice_And_Counted_As_The_Overview_Counts_It()
    {
        var (site, day, written) = await VisitedAsync();
        var copies = written.Where(report => report.VisitorKey == "reader").ToArray();
        var from = Midnight(day);
        var to = Midnight(day.AddDays(2));

        await WriteAsync(copies);
        await KeptActivity.CatchUpAsync(stack, site, verify: true);

        var rows = await KeptActivity.RowsAsync(stack, site.Id);

        rows.Select(row => (Guid)row["event_id"]!).Should().BeEquivalentTo(written.Concat(copies).Select(report => report.EventId));
        (await KeptActivity.OverviewAsync(stack, site.Id, from, to)).Should().Be(await CountedAsync(site.Id, from, to));
    }

    /// <summary>
    /// A day worked out again — by a build whose statements differ, here by forgetting it was kept —
    /// keeps the same rows under a new generation, and the rows it replaces stay for whoever may still
    /// be reading them.
    /// </summary>
    [Fact]
    public async Task A_Day_Worked_Out_Again_Keeps_The_Same_Rows_And_Leaves_The_Old_Ones_For_A_While()
    {
        var (site, day, _) = await VisitedAsync();

        await KeptActivity.CatchUpAsync(stack, site, verify: true);
        var first = await KeptActivity.RowsAsync(stack, site.Id);

        await KeptActivity.ForgetAsync(stack, site.Id);
        await KeptActivity.CatchUpAsync(stack, site, verify: true);
        var again = await KeptActivity.RowsAsync(stack, site.Id);

        again.Select(Placed).Should().Equal(first.Select(Placed));
        again.Select(row => row["generation"]).Should().NotIntersectWith(first.Select(row => row["generation"]));
        (await KeptActivity.GenerationsAsync(stack, site.Id)).Where(rows => rows.Day == day).Should().HaveCount(2);
    }

    /// <summary>
    /// A report that reaches the store late changes the tally of every day whose working-out reads it,
    /// so the next comparison works those days out again and leaves the rest as they were. Between
    /// comparisons a kept day is taken as unchanged.
    /// </summary>
    [Fact]
    public async Task A_Report_That_Arrives_Late_Has_The_Days_That_Read_It_Worked_Out_Again()
    {
        var (site, day, _) = await VisitedAsync();
        var clock = new FakeTimeProvider(Now);

        await KeptActivity.CatchUpAsync(stack, site, verify: true, clock);
        var before = (await KeptActivity.RecordsAsync(stack, site.Id)).ToDictionary(record => record.Day);

        var late = Page(site.Id, Midnight(day).AddHours(18), "late-reader", "/posts/hello", IngestSurface.BrowserTracker);
        await WriteAsync(late);

        await KeptActivity.CatchUpAsync(stack, site, verify: false, clock);
        (await KeptActivity.RecordsAsync(stack, site.Id)).Should().OnlyContain(record => record.Generation == before[record.Day].Generation);

        await KeptActivity.CatchUpAsync(stack, site, verify: true, clock);
        var after = (await KeptActivity.RecordsAsync(stack, site.Id)).ToDictionary(record => record.Day);

        after[day].Generation.Should().NotBe(before[day].Generation);
        after[day.AddDays(1)].Generation.Should().NotBe(before[day.AddDays(1)].Generation);
        after[day.AddDays(2)].Generation.Should().Be(before[day.AddDays(2)].Generation, "its working-out does not read the late report");
        (await KeptActivity.RowsAsync(stack, site.Id)).Should().ContainSingle(row => (Guid)row["event_id"]! == late.EventId);
    }

    /// <summary>
    /// Rows nobody reads any more are deleted once a question that read the record they replaced has had
    /// time to finish, and the rows a reader takes are left as they were.
    /// </summary>
    [Fact]
    public async Task Rows_A_Newer_Working_Out_Replaced_Are_Cleared_Once_Nobody_Can_Be_Reading_Them()
    {
        var (site, _, _) = await VisitedAsync();

        await KeptActivity.CatchUpAsync(stack, site, verify: true);
        var replaced = (await KeptActivity.GenerationsAsync(stack, site.Id)).Select(rows => rows.Generation).ToHashSet();

        await KeptActivity.ForgetAsync(stack, site.Id);
        await KeptActivity.CatchUpAsync(stack, site, verify: true);
        var current = await KeptActivity.RowsAsync(stack, site.Id);

        (await KeptActivity.GenerationsAsync(stack, site.Id)).Should().Contain(rows => replaced.Contains(rows.Generation));

        await KeptActivity.CatchUpAsync(stack, site, verify: true, new FakeTimeProvider(Now + GenerationsToClear.Grace + TimeSpan.FromMinutes(1)));

        (await KeptActivity.GenerationsAsync(stack, site.Id)).Should().NotContain(rows => replaced.Contains(rows.Generation));
        (await KeptActivity.RowsAsync(stack, site.Id)).Select(Placed).Should().Equal(current.Select(Placed));
    }

    private DateTimeOffset Now => stack.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    private TimeSpan Idle => stack.Services.GetRequiredService<IOptions<ClassificationOptions>>().Value.IdleTimeout;

    /// <summary>
    /// A new website, and the visits around a UTC day five days back: a whole visit either side of it,
    /// and every visit touching it, long over whenever the suite runs.
    /// </summary>
    private async Task<(Site Site, DateOnly Day, RawEvent[] Written)> VisitedAsync()
    {
        var site = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.{Domain}");
        var day = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-5);
        var written = Visits(site.Id, day);

        await WriteAsync(written);

        return (site, day, written);
    }

    /// <summary>
    /// The visits: the reader's two pages, the first reported by the website's server and answered by
    /// their browser; a visit from late evening past midnight; a page reported with no visitor key; and a
    /// reading of a page its visitor was never seen arriving at.
    /// </summary>
    private static RawEvent[] Visits(Guid siteId, DateOnly day) =>
    [
        Page(siteId, Morning(day), "as-the-server-saw-them", "/posts/hello", IngestSurface.NextJsMiddleware, "delivery-1"),
        Page(siteId, Morning(day).AddSeconds(1), "reader", "/posts/hello", IngestSurface.BrowserTracker, "delivery-1"),
        Page(siteId, Morning(day).AddMinutes(5), "reader", "/about", IngestSurface.BrowserTracker),
        Page(siteId, LateEvening(day), "night-owl", "/", IngestSurface.BrowserTracker),
        Page(siteId, Midnight(day.AddDays(1)).AddMinutes(10), "night-owl", "/posts/late", IngestSurface.BrowserTracker),
        Page(siteId, Midnight(day).AddHours(15), string.Empty, "/feed", IngestSurface.BrowserTracker),
        Report(siteId, Midnight(day).AddHours(12), "stray", "/posts/hello", EventKind.Engagement),
    ];

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    private static DateTimeOffset Morning(DateOnly day) => Midnight(day).AddHours(9);

    private static DateTimeOffset LateEvening(DateOnly day) => Midnight(day).AddHours(23).AddMinutes(50);

    private static RawEvent Page(
        Guid siteId,
        DateTimeOffset at,
        string visitorKey,
        string path,
        IngestSurface surface,
        string? correlationId = null) =>
        Report(siteId, at, visitorKey, path, EventKind.PageView) with { Surface = surface, CorrelationId = correlationId };

    private static RawEvent Report(Guid siteId, DateTimeOffset at, string visitorKey, string path, EventKind kind) => new()
    {
        EventId = Guid.CreateVersion7(at),
        SiteId = siteId,
        Kind = kind,
        Surface = IngestSurface.BrowserTracker,
        ServerTimestamp = at,
        VisitorKey = visitorKey,
        Host = Domain,
        Path = path,
    };

    /// <summary>What a kept row says about its report, apart from which working-out wrote it.</summary>
    private static (Guid Event, DateOnly Day, string VisitorKey, DateTimeOffset? Began, bool Opens, bool Again) Placed(
        Dictionary<string, object?> row) =>
        (
            (Guid)row["event_id"]!,
            Day(row["owned_day"]),
            (string)row["visitor_key"]!,
            row["visit_started_at"] is null ? null : Instant(row["visit_started_at"]),
            (bool)row["opens_page"]!,
            (bool)row["is_second_sighting"]!);

    private static DateOnly Day(object? value) => DateOnly.FromDateTime((DateTime)value!);

    private static DateTimeOffset Instant(object? value) =>
        new(DateTime.SpecifyKind((DateTime)value!, DateTimeKind.Utc));

    private Task WriteAsync(params RawEvent[] events) =>
        stack.Services.GetRequiredService<IEventSink>().WriteBatchAsync(events, Cancellation.Token);

    /// <summary>What the overview counts from the reports of a stretch, everybody included.</summary>
    private async Task<(long PageViews, long Visitors, long Events)> CountedAsync(Guid siteId, DateTimeOffset from, DateTimeOffset to)
    {
        var overview = await stack.Services.GetRequiredService<ITelemetryQueries>().GetOverviewAsync(
            new TenantScope(siteId, Guid.NewGuid(), SiteRole.Viewer, "Etc/UTC", DateTimeOffset.UnixEpoch),
            new OverviewQuery(new TimeRange(from, to)),
            Cancellation.Token);

        return (overview.PageViews, overview.Visitors, overview.Events);
    }
}
