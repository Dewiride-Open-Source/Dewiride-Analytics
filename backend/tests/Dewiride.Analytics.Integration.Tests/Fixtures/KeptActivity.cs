using System.Collections.Immutable;
using ClickHouse.Driver;
using ClickHouse.Driver.Utility;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Dewiride.Analytics.Domain.Sites;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Integration.Tests.Fixtures;

/// <summary>
/// Runs a round of keeping a website's days worked out, and reads back what was kept.
/// </summary>
/// <remarks>
/// A round that fails a stretch says so in its log and carries on, which is right for the engine and
/// useless to a test: the assertions after it would fail for a reason nothing names. So every round
/// run here insists that nothing was logged above information.
/// </remarks>
internal static class KeptActivity
{
    /// <summary>
    /// Runs one round, as the background work does.
    /// </summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="site">The website.</param>
    /// <param name="verify">Whether the round compares every kept day with the reports held.</param>
    /// <param name="clock">The present moment the round decides by; the stack's clock where none is given.</param>
    /// <returns>A task that completes once the round has finished.</returns>
    public static async Task CatchUpAsync(AnalyticsStackFixture stack, Site site, bool verify, TimeProvider? clock = null)
    {
        await using var scope = stack.Services.CreateAsyncScope();

        var services = scope.ServiceProvider;
        var logger = new FakeLogger<ActivityKeeping>();
        var keeping = new ActivityKeeping(
            services.GetRequiredService<ISiteRoster>(),
            services.GetRequiredService<IActivityKeeper>(),
            services.GetRequiredService<IOptions<ActivityKeepingOptions>>(),
            services.GetRequiredService<IOptions<ClassificationOptions>>(),
            clock ?? services.GetRequiredService<TimeProvider>(),
            logger);

        await keeping.CatchUpAsync(new SiteRegistration(site.Id, site.Domain, site.CreatedAt, site.TimeZoneId), verify, Cancellation.Token);

        logger.Collector.GetSnapshot().Where(record => record.Level > LogLevel.Information)
            .Should().BeEmpty("a round that failed part of the way would leave nothing for the test to read");
    }

    /// <summary>The newest record of every day kept for a website, oldest day first.</summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="siteId">The website.</param>
    /// <returns>The records.</returns>
    public static Task<ImmutableArray<KeptDay>> RecordsAsync(AnalyticsStackFixture stack, Guid siteId) =>
        stack.Services.GetRequiredService<IActivityKeeper>().ReadKeptAsync(siteId, Cancellation.Token);

    /// <summary>Every day and generation rows were kept under for a website.</summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="siteId">The website.</param>
    /// <returns>The days and generations.</returns>
    public static Task<ImmutableArray<KeptGeneration>> GenerationsAsync(AnalyticsStackFixture stack, Guid siteId) =>
        stack.Services.GetRequiredService<IActivityKeeper>().ListGenerationsAsync(siteId, Cancellation.Token);

    /// <summary>How this build works a day out.</summary>
    /// <param name="stack">The running stack.</param>
    /// <returns>The fingerprint.</returns>
    public static string Fingerprint(AnalyticsStackFixture stack) =>
        stack.Services.GetRequiredService<IActivityKeeper>()
            .FingerprintFor(stack.Services.GetRequiredService<IOptions<ClassificationOptions>>().Value.IdleTimeout);

    /// <summary>
    /// The rows a reader takes for a website: those of the generation each day's newest record names.
    /// </summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="siteId">The website.</param>
    /// <returns>The rows, in the order their reports arrived, keyed by column name.</returns>
    public static Task<List<Dictionary<string, object?>>> RowsAsync(AnalyticsStackFixture stack, Guid siteId) =>
        TelemetryStore.RowsAsync(
            Client(stack),
            """
            SELECT
                event_id,
                owned_day,
                generation,
                server_ts,
                kind,
                surface,
                visitor_key,
                path,
                visit_started_at,
                opens_page,
                is_second_sighting
            FROM reconciled_events
            WHERE site_id = {site_id:UUID}
              AND (owned_day, generation) IN
              (
                  SELECT day, argMax(generation, (kept_at, generation))
                  FROM reconciled_days
                  WHERE site_id = {site_id:UUID}
                  GROUP BY day
              )
            ORDER BY server_ts, event_id
            """,
            TelemetryStore.Bind("site_id", siteId));

    /// <summary>
    /// Counts a stretch from the rows a reader takes, exactly as the overview counts it from reports.
    /// </summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="siteId">The website.</param>
    /// <param name="from">The first instant.</param>
    /// <param name="to">The first instant after.</param>
    /// <returns>Pages delivered, visitors who opened one, and reports.</returns>
    public static async Task<(long PageViews, long Visitors, long Events)> OverviewAsync(
        AnalyticsStackFixture stack,
        Guid siteId,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        var parameters = TelemetryStore.Bind("site_id", siteId);
        parameters.AddParameter("from_ms", from.ToUnixTimeMilliseconds());
        parameters.AddParameter("to_ms", to.ToUnixTimeMilliseconds());

        var row = (await TelemetryStore.RowsAsync(
            Client(stack),
            """
            SELECT
                toInt64(sum(page_views)) AS page_views,
                toInt64(uniqExactIf(visitor_key, visitor_key != '' AND delivered > 0)) AS visitors,
                toInt64(sum(reports)) AS events
            FROM
            (
                SELECT
                    visitor_key,
                    count() AS reports,
                    greatest(
                        countIf(kind = 'PageView' AND surface IN ('BrowserTracker', 'NoScriptPixel')),
                        countIf(kind = 'PageView' AND surface NOT IN ('BrowserTracker', 'NoScriptPixel'))) AS delivered,
                    if(visitor_key = '', countIf(kind = 'PageView'), delivered) AS page_views
                FROM reconciled_events
                WHERE site_id = {site_id:UUID}
                  AND (owned_day, generation) IN
                  (
                      SELECT day, argMax(generation, (kept_at, generation))
                      FROM reconciled_days
                      WHERE site_id = {site_id:UUID}
                      GROUP BY day
                  )
                  AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                  AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                GROUP BY visitor_key, path
            )
            """,
            parameters)).Single();

        return ((long)row["page_views"]!, (long)row["visitors"]!, (long)row["events"]!);
    }

    /// <summary>
    /// Forgets that any of a website's days were kept, as a build that works days out differently would
    /// see them, so the next round works every one of them out again.
    /// </summary>
    /// <param name="stack">The running stack.</param>
    /// <param name="siteId">The website.</param>
    /// <returns>A task that completes once the records are gone.</returns>
    public static Task ForgetAsync(AnalyticsStackFixture stack, Guid siteId) =>
        Client(stack).ExecuteNonQueryAsync(
            "DELETE FROM reconciled_days WHERE site_id = {site_id:UUID}",
            TelemetryStore.Bind("site_id", siteId),
            cancellationToken: Cancellation.Token);

    private static IClickHouseClient Client(AnalyticsStackFixture stack) =>
        stack.Services.GetRequiredService<IClickHouseClient>();
}
