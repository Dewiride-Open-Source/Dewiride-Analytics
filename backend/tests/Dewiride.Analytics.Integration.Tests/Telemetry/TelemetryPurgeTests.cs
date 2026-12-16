using ClickHouse.Driver;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Consolidation;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Domain.Telemetry;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;

namespace Dewiride.Analytics.Integration.Tests.Telemetry;

/// <summary>
/// Proves that emptying the telemetry store of one site empties it of that site and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// Every site-scoped table is partitioned by month and sorted by site, so there is no partition
/// belonging to a single site and nothing to drop wholesale. What is left is deleting by
/// predicate, and a predicate is exactly the sort of thing that can be right about the rows it
/// removes and wrong about the rows it leaves. A store shared by every site on an installation
/// makes that the more expensive half of the mistake.
/// </para>
/// <para>
/// The call is expected to return only once the rows have stopped answering queries, which is what
/// lets the control-plane row be deleted afterwards on the understanding that the telemetry is
/// already gone. Every assertion here reads the store back immediately, with nothing waiting in
/// between, so a deletion merely accepted for later would fail these tests.
/// </para>
/// </remarks>
/// <param name="stack">The running stack.</param>
[Collection(SharedStackDefinition.Name)]
public sealed class TelemetryPurgeTests(AnalyticsStackFixture stack)
{
    private static readonly DateTimeOffset Midnight = StillHeld.Midnight;

    [Fact]
    public async Task Everything_Measured_For_A_Site_Is_Deleted()
    {
        var siteId = Guid.NewGuid();

        await WriteAsync(
            Page(siteId, Midnight.AddHours(1), "visitor-a", "/"),
            Page(siteId, Midnight.AddHours(2), "visitor-b", "/posts/hello"),
            Page(siteId, Midnight.AddHours(3), "visitor-c", "/pricing"));

        (await ActivityCountAsync(siteId)).Should().Be(3);

        await PurgeAsync(siteId);

        (await ActivityCountAsync(siteId)).Should().Be(0);
    }

    /// <summary>
    /// One store holds every site on an installation, so the predicate that empties one of them is
    /// the only thing keeping the rest. A removal that took a neighbour's traffic with it would be
    /// invisible to the person who asked for it and unrecoverable for the person who did not.
    /// </summary>
    [Fact]
    public async Task Nothing_Belonging_To_Another_Site_Is_Touched()
    {
        var going = Guid.NewGuid();
        var staying = Guid.NewGuid();

        await WriteAsync(
            Page(going, Midnight.AddHours(1), "visitor-a", "/"),
            Page(going, Midnight.AddHours(2), "visitor-b", "/posts/hello"),
            Page(staying, Midnight.AddHours(1), "neighbour", "/"),
            Page(staying, Midnight.AddHours(2), "neighbour", "/posts/hello"),
            Page(staying, Midnight.AddHours(3), "passer-by", "/pricing"));

        await PurgeAsync(going);

        (await ActivityCountAsync(going)).Should().Be(0);
        (await ActivityCountAsync(staying)).Should().Be(3);
    }

    /// <summary>
    /// A site added and removed before anything reported for it is an ordinary thing to do, and
    /// the removal it is part of must not fail on the way through.
    /// </summary>
    [Fact]
    public async Task A_Site_Nothing_Was_Measured_For_Is_Purged_Without_Complaint()
    {
        var siteId = Guid.NewGuid();

        await PurgeAsync(siteId);

        (await ActivityCountAsync(siteId)).Should().Be(0);
    }

    /// <summary>
    /// Purging what has already been purged is what a retry looks like, and a removal is retried
    /// whenever the first attempt was interrupted after the telemetry went and before the
    /// control-plane row did.
    /// </summary>
    [Fact]
    public async Task Purging_The_Same_Site_Twice_Leaves_The_Same_Answer()
    {
        var siteId = Guid.NewGuid();

        await WriteAsync(Page(siteId, Midnight.AddHours(1), "visitor-a", "/"));

        await PurgeAsync(siteId);
        await PurgeAsync(siteId);

        (await ActivityCountAsync(siteId)).Should().Be(0);
    }

    /// <summary>
    /// Whose crawler a visit was is kept beside the visit, by site. A removed site's answers would
    /// otherwise outlive everything they describe, with nothing left to name them by.
    /// </summary>
    [Fact]
    public async Task The_Answers_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do()
    {
        var going = Guid.NewGuid();
        var staying = Guid.NewGuid();
        var answer = new NameConfirmation("crawler:1", Yesterday, "Yandex");

        await KeepAsync(going, answer);
        await KeepAsync(staying, answer);

        await PurgeAsync(going);

        (await KeptCountAsync(going)).Should().Be(0);
        (await KeptCountAsync(staying)).Should().Be(1);
    }

    /// <summary>
    /// A website's kept months never expire, so removing the website is the only thing that ever
    /// deletes them — and it deletes those of that website alone.
    /// </summary>
    [Fact]
    public async Task The_Months_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do()
    {
        var calendar = new ZoneCalendar("Etc/UTC");
        var month = ZoneCalendar.FirstOf(calendar.DateOf(Yesterday)).AddMonths(-2);
        var going = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var staying = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");

        await KeptRecord.KeepAsync(stack, KeptRecord.Counted(going, calendar, month, 10));
        await KeptRecord.KeepAsync(stack, KeptRecord.Counted(staying, calendar, month, 10));

        await PurgeAsync(going.Id);

        (await KeptRecord.WrittenAsync(stack, going.Id)).Should().Be(0);
        (await KeptRecord.WrittenAsync(stack, staying.Id)).Should().Be(1);
    }

    /// <summary>
    /// A website's months of posts never expire either, and hold the paths of its posts, so removing
    /// the website deletes them with everything else it had — and those of that website alone.
    /// </summary>
    [Fact]
    public async Task The_Post_Months_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do()
    {
        var calendar = new ZoneCalendar("Etc/UTC");
        var month = ZoneCalendar.FirstOf(calendar.DateOf(Yesterday)).AddMonths(-2);
        var going = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var staying = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var read = new PathMonthViews("/posts/hello/", 3, 1);

        await KeptPosts.KeepAsync(stack, KeptPosts.Counted(going, calendar, month, "listed", Yesterday, read));
        await KeptPosts.KeepAsync(stack, KeptPosts.Counted(staying, calendar, month, "listed", Yesterday, read));

        await PurgeAsync(going.Id);

        (await KeptPosts.WrittenAsync(stack, going.Id)).Should().Be(0);
        (await KeptPosts.WrittenAsync(stack, staying.Id)).Should().Be(1);
    }

    /// <summary>
    /// A website's months of pages never expire either, and hold paths whoever visited it asked for, so
    /// removing the website deletes them with everything else it had — and those of that website alone.
    /// </summary>
    [Fact]
    public async Task The_Page_Months_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do()
    {
        var calendar = new ZoneCalendar("Etc/UTC");
        var month = ZoneCalendar.FirstOf(calendar.DateOf(Yesterday)).AddMonths(-2);
        var going = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var staying = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var read = new PathMonthViews("/pricing/", 3, 1);
        var leftOut = new PagesLeftOut(2, 2, 0);

        await KeptPageMonths.KeepAsync(stack, KeptPageMonths.Counted(going, calendar, month, Yesterday, leftOut, read));
        await KeptPageMonths.KeepAsync(stack, KeptPageMonths.Counted(staying, calendar, month, Yesterday, leftOut, read));

        await PurgeAsync(going.Id);

        (await KeptPageMonths.WrittenAsync(stack, going.Id)).Should().Be(0);
        (await KeptPageMonths.WrittenAsync(stack, staying.Id)).Should().Be(1);
    }

    /// <summary>
    /// A website's days kept worked out are copies of its reports, so removing the website deletes them
    /// and the record of each day with everything else it had — and those of that website alone.
    /// </summary>
    [Fact]
    public async Task The_Days_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do()
    {
        var going = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var staying = await ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");
        var visited = Yesterday.AddDays(-4);

        await WriteAsync(Page(going.Id, visited, "visitor-a", "/"), Page(staying.Id, visited, "visitor-a", "/"));
        await KeptActivity.CatchUpAsync(stack, going, verify: true);
        await KeptActivity.CatchUpAsync(stack, staying, verify: true);

        await PurgeAsync(going.Id);

        (await KeptActivity.GenerationsAsync(stack, going.Id)).Should().BeEmpty();
        (await KeptActivity.RecordsAsync(stack, going.Id)).Should().BeEmpty();
        (await KeptActivity.GenerationsAsync(stack, staying.Id)).Should().ContainSingle();
        (await KeptActivity.RecordsAsync(stack, staying.Id)).Should().NotBeEmpty();
    }

    private DateTimeOffset Yesterday =>
        stack.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddDays(-1);

    private Task PurgeAsync(Guid siteId) =>
        stack.Services.GetRequiredService<ITelemetryPurge>().PurgeSiteAsync(siteId, Cancellation.Token);

    private Task KeepAsync(Guid siteId, NameConfirmation answer) =>
        stack.Services.GetRequiredService<INameConfirmationStore>()
            .RecordAsync(siteId, [answer], Yesterday, Cancellation.Token);

    private async Task<ulong> KeptCountAsync(Guid siteId) =>
        await TelemetryStore.ScalarAsync<ulong>(
            stack.Services.GetRequiredService<IClickHouseClient>(),
            "SELECT count() FROM name_confirmations WHERE site_id = {site_id:UUID}",
            TelemetryStore.Bind("site_id", siteId));

    private Task WriteAsync(params RawEvent[] events) =>
        stack.Services.GetRequiredService<IEventSink>().WriteBatchAsync(events, Cancellation.Token);

    private async Task<ulong> ActivityCountAsync(Guid siteId) =>
        await TelemetryStore.ScalarAsync<ulong>(
            stack.Services.GetRequiredService<IClickHouseClient>(),
            "SELECT count() FROM events WHERE site_id = {site_id:UUID}",
            TelemetryStore.Bind("site_id", siteId));

    private static RawEvent Page(Guid siteId, DateTimeOffset at, string visitorKey, string path) => new()
    {
        EventId = Guid.CreateVersion7(at),
        SiteId = siteId,
        Kind = EventKind.PageView,
        Surface = IngestSurface.BrowserTracker,
        ServerTimestamp = at,
        VisitorKey = visitorKey,
        Host = "example.com",
        Path = path,
    };
}
