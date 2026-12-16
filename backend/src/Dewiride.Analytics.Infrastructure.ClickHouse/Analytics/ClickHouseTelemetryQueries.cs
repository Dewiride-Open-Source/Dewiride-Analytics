using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using ClickHouse.Driver;
using ClickHouse.Driver.ADO.Parameters;
using ClickHouse.Driver.ADO.Readers;
using ClickHouse.Driver.Utility;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Classification.Sessions;
using Dewiride.Analytics.Domain.Telemetry;
using Microsoft.Extensions.Options;
using Column = Dewiride.Analytics.Infrastructure.ClickHouse.Analytics.AnalyticsSqlCompiler.LiveVisitorColumn;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Reads the telemetry store through the compiled analytics vocabulary.
/// </summary>
/// <remarks>
/// Every question is asked on its turn (<see cref="TelemetryReadGate"/>), so a screen asking a dozen at
/// once is answered a few at a time rather than refused by a store that ran out of room for them all.
/// A question that counts a window's reports, or the visits that began in it, reads the website's
/// settled days from the rows kept of them and works out only the rest (<see cref="KeptReports"/>).
/// </remarks>
/// <param name="client">Telemetry store client.</param>
/// <param name="origin">When this installation began keeping months.</param>
/// <param name="gate">The turns the dashboard's questions take at the store.</param>
/// <param name="classification">
/// How long a visitor may be quiet before a new visit begins, which the kept days were worked out with.
/// </param>
/// <param name="keeping">Whether the engine keeps days at all.</param>
internal sealed class ClickHouseTelemetryQueries(
    IClickHouseClient client,
    KeepingOrigin origin,
    TelemetryReadGate gate,
    IOptions<ClassificationOptions> classification,
    IOptions<ActivityKeepingOptions> keeping) : ITelemetryQueries
{
    /// <inheritdoc />
    public Task<OverviewResult> GetOverviewAsync(
        TenantScope scope,
        OverviewQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadOverviewAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="OverviewQuery"/>.</summary>
    private static async Task<OverviewResult> ReadOverviewAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        // An aggregate with no grouping always produces exactly one row, including over an empty
        // window, where it produces zeroes.
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new OverviewResult(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2))
            : default;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TimeSeriesPoint>> GetTimeSeriesAsync(
        TenantScope scope,
        TimeSeriesQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadPointsAsync, cancellationToken);

    /// <inheritdoc />
    public Task<SitePages> GetSitePagesAsync(
        TenantScope scope,
        SitePagesQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSitePagesAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SitePagesQuery"/>.</summary>
    private static async Task<SitePages> ReadSitePagesAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var pages = ImmutableArray.CreateBuilder<SitePageRow>();
        var totalPageViews = 0L;
        var totalPaths = 0L;
        var mostPageViews = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pages.Add(new SitePageRow(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));

            // The three window figures are the same on every row, and there is nowhere else to
            // read them from. A slice with nothing in it — an empty window, or one asked for past
            // the end of the list — returns no rows, and nought is the honest answer for all
            // three rather than a figure invented to fill them.
            totalPageViews = reader.GetInt64(3);
            totalPaths = reader.GetInt64(4);
            mostPageViews = reader.GetInt64(5);
        }

        return new SitePages(totalPageViews, totalPaths, mostPageViews, pages.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<SiteActions> GetSiteActionsAsync(
        TenantScope scope,
        SiteActionsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteActionsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteActionsQuery"/>.</summary>
    private static async Task<SiteActions> ReadSiteActionsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var controls = ImmutableArray.CreateBuilder<SiteActionRow>();
        var totalPresses = 0L;
        var totalControls = 0L;
        var mostPresses = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // The statement reads the kind out as text, so anything this table does not hold is a
            // control described in terms this product does not recognise.
            controls.Add(new SiteActionRow(
                reader.GetString(0),
                StoredNames.ControlKinds.TryGetValue(reader.GetString(1), out var control)
                    ? control
                    : ControlKind.Unknown,
                reader.GetInt64(2),
                reader.GetInt64(3)));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for all three.
            totalPresses = reader.GetInt64(4);
            totalControls = reader.GetInt64(5);
            mostPresses = reader.GetInt64(6);
        }

        return new SiteActions(totalPresses, totalControls, mostPresses, controls.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<SiteLocations> GetSiteLocationsAsync(
        TenantScope scope,
        SiteLocationsQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteLocationsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteLocationsQuery"/>.</summary>
    private static async Task<SiteLocations> ReadSiteLocationsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var places = ImmutableArray.CreateBuilder<SiteLocationRow>();
        var totalVisitors = 0L;
        var totalPlaces = 0L;
        var mostVisitors = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            places.Add(new SiteLocationRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetInt64(3)));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for all three.
            totalVisitors = reader.GetInt64(4);
            totalPlaces = reader.GetInt64(5);
            mostVisitors = reader.GetInt64(6);
        }

        return new SiteLocations(totalVisitors, totalPlaces, mostVisitors, places.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<SiteSources> GetSiteSourcesAsync(
        TenantScope scope,
        SiteSourcesQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteSourcesAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteSourcesQuery"/>.</summary>
    private static async Task<SiteSources> ReadSiteSourcesAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var sources = ImmutableArray.CreateBuilder<SiteSourceRow>();
        var totalVisitors = 0L;
        var totalSources = 0L;
        var mostVisitors = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sources.Add(new SiteSourceRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetString(5),
                reader.GetByte(6) == 1));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for all three.
            totalVisitors = reader.GetInt64(7);
            totalSources = reader.GetInt64(8);
            mostVisitors = reader.GetInt64(9);
        }

        return new SiteSources(totalVisitors, totalSources, mostVisitors, sources.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SiteSourceCrawlerRow>> GetSiteSourceCrawlersAsync(
        TenantScope scope,
        SiteSourceCrawlersQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteSourceCrawlersAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteSourceCrawlersQuery"/>.</summary>
    private static async Task<IReadOnlyList<SiteSourceCrawlerRow>> ReadSiteSourceCrawlersAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var rows = new List<SiteSourceCrawlerRow>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new SiteSourceCrawlerRow(
                StoredNames.Categories[reader.GetString(0)],
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                reader.GetInt64(4)));
        }

        return rows;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SiteDeviceKindRow>> GetSiteDeviceKindsAsync(
        TenantScope scope,
        SiteDeviceKindsQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteDeviceKindsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteDeviceKindsQuery"/>.</summary>
    private static async Task<IReadOnlyList<SiteDeviceKindRow>> ReadSiteDeviceKindsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var devices = new List<SiteDeviceKindRow>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // The statement reads the kind out as text and leaves it empty where nothing was
            // established, so anything this table does not hold is the unresolved group.
            devices.Add(new SiteDeviceKindRow(
                StoredNames.DeviceClasses.TryGetValue(reader.GetString(0), out var device)
                    ? device
                    : DeviceClass.Unknown,
                reader.GetInt64(1),
                reader.GetInt64(2)));
        }

        return devices;
    }

    /// <inheritdoc />
    public Task<SiteSoftware> GetSiteSoftwareAsync(
        TenantScope scope,
        SiteSoftwareQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteSoftwareAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteSoftwareQuery"/>.</summary>
    private static async Task<SiteSoftware> ReadSiteSoftwareAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var names = ImmutableArray.CreateBuilder<SiteSoftwareRow>();
        var totalVisitors = 0L;
        var totalNames = 0L;
        var mostVisitors = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new SiteSoftwareRow(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for all three.
            totalVisitors = reader.GetInt64(3);
            totalNames = reader.GetInt64(4);
            mostVisitors = reader.GetInt64(5);
        }

        return new SiteSoftware(totalVisitors, totalNames, mostVisitors, names.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<SiteEngagement> GetSiteEngagementAsync(
        TenantScope scope,
        SiteEngagementQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteEngagementAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteEngagementQuery"/>.</summary>
    private static async Task<SiteEngagement> ReadSiteEngagementAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        // An aggregate with no grouping always produces exactly one row, including over an empty
        // window, where it produces zeroes.
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SiteEngagement(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt32(2),
                reader.GetInt64(3),
                new ScrollReach(
                    reader.GetInt64(4),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    reader.GetInt64(7)))
            : new SiteEngagement(0, 0, 0, 0, default);
    }

    /// <inheritdoc />
    public Task<SitePageEngagement> GetSitePageEngagementAsync(
        TenantScope scope,
        SitePageEngagementQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSitePageEngagementAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SitePageEngagementQuery"/>.</summary>
    private static async Task<SitePageEngagement> ReadSitePageEngagementAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var pages = ImmutableArray.CreateBuilder<SitePageEngagementRow>();
        var totalPages = 0L;
        var longestMedianEngagedMs = 0;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pages.Add(new SitePageEngagementRow(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetInt64(4)));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for both.
            totalPages = reader.GetInt64(5);
            longestMedianEngagedMs = reader.GetInt32(6);
        }

        return new SitePageEngagement(totalPages, longestMedianEngagedMs, pages.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<SiteVisitShape> GetSiteVisitShapeAsync(
        TenantScope scope,
        SiteVisitShapeQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteVisitShapeAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteVisitShapeQuery"/>.</summary>
    private static async Task<SiteVisitShape> ReadSiteVisitShapeAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        // An aggregate with no grouping always produces exactly one row, including over a window
        // holding no visits at all, where it produces zeroes.
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SiteVisitShape(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2))
            : default;
    }

    /// <inheritdoc />
    public Task<SiteVisitFlow> GetSiteVisitFlowAsync(
        TenantScope scope,
        SiteVisitFlowQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteVisitFlowAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteVisitFlowQuery"/>.</summary>
    private static async Task<SiteVisitFlow> ReadSiteVisitFlowAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var pages = ImmutableArray.CreateBuilder<SiteVisitFlowRow>();
        var totalVisits = 0L;
        var totalPaths = 0L;
        var mostVisits = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pages.Add(new SiteVisitFlowRow(reader.GetString(0), reader.GetInt64(1)));

            // The same on every row, and nowhere else to read them from. A slice with nothing in
            // it returns no rows at all, and nought is the honest answer for all three.
            totalVisits = reader.GetInt64(2);
            totalPaths = reader.GetInt64(3);
            mostVisits = reader.GetInt64(4);
        }

        return new SiteVisitFlow(totalVisits, totalPaths, mostVisits, pages.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<VisitJourney> GetSiteVisitJourneyAsync(
        TenantScope scope,
        SiteVisitJourneyQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteVisitJourneyAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteVisitJourneyQuery"/>.</summary>
    private static async Task<VisitJourney> ReadSiteVisitJourneyAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var steps = ImmutableArray.CreateBuilder<VisitStep>();
        var context = VisitContext.Nothing;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // The statement lays arrivals and presses end to end in one ordered list and marks
            // which each row is. A press carries no reading and an arrival carries no control, so
            // every row is read for the half of the shape that belongs to it.
            steps.Add(new VisitStep(
                reader.GetDateTimeOffset(0),
                reader.GetString(2),
                Observed(reader.GetInt16(3)),
                Observed(reader.GetInt32(4)),
                Observed(reader.GetInt16(5)),
                reader.GetByte(1) == 1 ? Operated(reader) : null));

            // Settled over the whole visit and repeated on every row, so it is read once and the
            // rows after the first say the same thing. A visit with no steps says nothing, which
            // is what an identity naming no visit here answers with.
            context = Established(reader, JourneyContextColumn);
        }

        return new VisitJourney(context, steps.DrainToImmutable());
    }

    /// <summary>
    /// Where the account of what the visit was begins on a row of a single opened visit.
    /// </summary>
    private const int JourneyContextColumn = 10;

    /// <summary>
    /// Reads what could be established about the visitor behind a visit.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read by the list and by the opened visit from the same eight columns in the same order, so
    /// the two cannot describe one visit two ways; only where the eight begin differs between the
    /// two rows.
    /// </para>
    /// <para>
    /// The kind of source and the kind of device both arrive as text, so anything the vocabulary
    /// does not hold reads as unrecognised rather than as a failure — on the same terms as the
    /// control a press was on. A visit the rebuild could not describe carries eight empty texts,
    /// which read as nothing established.
    /// </para>
    /// </remarks>
    /// <param name="reader">The open row.</param>
    /// <param name="first">Where the eight columns begin on it.</param>
    /// <returns>The account.</returns>
    private static VisitContext Established(ClickHouseDataReader reader, int first) =>
        new(
            reader.GetString(first),
            SendingSites.KindOf(reader.GetString(first + 1)),
            reader.GetString(first + 2),
            reader.GetString(first + 3),
            reader.GetString(first + 4),
            AsDevice(reader.GetString(first + 5)),
            reader.GetString(first + 6),
            reader.GetString(first + 7));

    /// <summary>
    /// Turns the statement's "not observed" back into nothing.
    /// </summary>
    /// <remarks>
    /// The statement carries what it could not measure as minus one rather than as nothing, because
    /// the store's counting functions refuse a condition that might be nothing. Every figure it
    /// applies to is one no surface can report as negative, so the two states stay distinct all the
    /// way from the column to the screen.
    /// </remarks>
    private static int? Observed(int value) => value < 0 ? null : value;

    /// <summary>
    /// Reads the control a press was on.
    /// </summary>
    /// <remarks>
    /// The kind and the sort of place it pointed at both arrive as text, so anything the stored
    /// vocabulary does not hold reads as unrecognised rather than as a failure. A row written by a
    /// later release of this product must not stop an earlier one from showing the visit.
    /// </remarks>
    /// <param name="reader">The open row.</param>
    /// <returns>What was operated.</returns>
    private static VisitPress Operated(ClickHouseDataReader reader) =>
        new(
            reader.GetString(6),
            StoredNames.ControlKinds.TryGetValue(reader.GetString(7), out var control)
                ? control
                : ControlKind.Unknown,
            NothingIfEmpty(reader.GetString(8)),
            StoredNames.TargetKinds.TryGetValue(reader.GetString(9), out var target)
                ? target
                : TargetKind.None);

    /// <summary>
    /// Renders a column the store holds as empty rather than as absent.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <returns>The text, or nothing where there was none.</returns>
    private static string? NothingIfEmpty(string value) => value.Length == 0 ? null : value;

    /// <inheritdoc />
    public Task<IReadOnlyList<TrafficBreakdownRow>> GetTrafficBreakdownAsync(
        TenantScope scope,
        TrafficBreakdownQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadTrafficBreakdownAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="TrafficBreakdownQuery"/>.</summary>
    private static async Task<IReadOnlyList<TrafficBreakdownRow>> ReadTrafficBreakdownAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var groups = new List<TrafficBreakdownRow>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            groups.Add(new TrafficBreakdownRow(
                StoredNames.Categories[reader.GetString(0)],
                StoredNames.Strengths[reader.GetString(1)],
                reader.GetInt64(2),
                reader.GetInt64(3)));
        }

        return groups;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The statement returns one row per category and bucket, ordered by both and filled so that
    /// every category covers the whole window. That is what lets the rows be read as runs: a change
    /// of category closes the run before it, and the bucket list is taken from the first run alone
    /// because every later one repeats it exactly.
    /// </remarks>
    public Task<TrafficSeries> GetTrafficSeriesAsync(
        TenantScope scope,
        TrafficSeriesQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadTrafficSeriesAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="TrafficSeriesQuery"/>.</summary>
    private static async Task<TrafficSeries> ReadTrafficSeriesAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var buckets = ImmutableArray.CreateBuilder<DateTimeOffset>();
        var groups = ImmutableArray.CreateBuilder<TrafficSeriesGroup>();
        var sessions = ImmutableArray.CreateBuilder<long>();
        var pageViews = ImmutableArray.CreateBuilder<long>();
        TrafficCategory? gathering = null;
        var firstRun = true;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var category = StoredNames.Categories[reader.GetString(0)];

            if (gathering is { } previous && previous != category)
            {
                Keep(groups, previous, sessions, pageViews);
                firstRun = false;
            }

            if (firstRun)
            {
                buckets.Add(reader.GetDateTimeOffset(1));
            }

            gathering = category;
            sessions.Add(reader.GetInt64(2));
            pageViews.Add(reader.GetInt64(3));
        }

        if (gathering is { } last)
        {
            Keep(groups, last, sessions, pageViews);
        }

        return new TrafficSeries(buckets.DrainToImmutable(), groups.DrainToImmutable());

        // A window holding nothing at all still comes back filled: with no category to group by,
        // the store invents one run of zeroes under the first name in its own enumeration. A
        // category that genuinely occurred has a count somewhere in it, so a run that is zero the
        // whole way along is that invention and never a real one.
        static void Keep(
            ImmutableArray<TrafficSeriesGroup>.Builder groups,
            TrafficCategory category,
            ImmutableArray<long>.Builder sessions,
            ImmutableArray<long>.Builder pageViews)
        {
            var counted = sessions.DrainToImmutable();
            var pages = pageViews.DrainToImmutable();

            if (counted.Any(count => count > 0))
            {
                groups.Add(new TrafficSeriesGroup(category, counted, pages));
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The company is kept only on a confirmed row. The statement reads it from the confirmation,
    /// which a claimed visit does not have, so the guard restates in the type what the statement
    /// already does rather than deciding anything of its own.
    /// </remarks>
    public Task<IReadOnlyList<AiCrawlerVisitsRow>> GetAiCrawlerVisitsAsync(
        TenantScope scope,
        AiCrawlerVisitsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadAiCrawlerVisitsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="AiCrawlerVisitsQuery"/>.</summary>
    private static async Task<IReadOnlyList<AiCrawlerVisitsRow>> ReadAiCrawlerVisitsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var rows = new List<AiCrawlerVisitsRow>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var confirmed = StoredNames.Categories[reader.GetString(0)] is TrafficCategory.KnownAiCrawler;

            rows.Add(new AiCrawlerVisitsRow(
                confirmed,
                confirmed ? reader.GetString(1) : string.Empty,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetInt64(5)));
        }

        return rows;
    }

    /// <inheritdoc />
    public Task<JudgedSessions> GetJudgedSessionsAsync(
        TenantScope scope,
        JudgedSessionsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadJudgedSessionsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="JudgedSessionsQuery"/>.</summary>
    private static async Task<JudgedSessions> ReadJudgedSessionsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var visits = ImmutableArray.CreateBuilder<JudgedSession>();
        var totalVisits = 0L;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            visits.Add(ToJudgedSession(reader));

            // The same on every row, and there is nowhere else to read it from. A slice with
            // nothing in it — an empty window, or one asked for past the end of the list —
            // returns no rows at all, and nought is the honest answer rather than a figure
            // invented to fill it.
            totalVisits = reader.GetInt64(TotalVisitsColumn);
        }

        return new JudgedSessions(totalVisits, visits.DrainToImmutable());
    }

    /// <summary>
    /// Where the whole-window count sits on a judged-visit row.
    /// </summary>
    /// <remarks>
    /// After the fourteen columns a verdict is built from and before the eight the visit's account
    /// is built from.
    /// </remarks>
    private const int TotalVisitsColumn = 14;

    /// <summary>
    /// Where the account of what the visit was begins on a judged-visit row: the eight columns
    /// after the count.
    /// </summary>
    private const int JudgedContextColumn = 15;

    /// <summary>
    /// Where the page the visit began on sits on a judged-visit row: straight after the eight
    /// columns its account is read from.
    /// </summary>
    private const int EntryPathColumn = 23;

    private static JudgedSession ToJudgedSession(ClickHouseDataReader reader)
    {
        var evidence = ToEvidence(reader);

        return new JudgedSession
        {
            SessionKey = reader.GetString(0),
            StartedAt = reader.GetDateTimeOffset(1),
            EndedAt = reader.GetDateTimeOffset(2),
            PageCount = (int)reader.GetFieldValue<uint>(3),
            Surfaces =
            [
                .. reader.GetFieldValue<string[]>(4).Select(name =>
                    StoredNames.Surfaces.TryGetValue(name, out var surface) ? surface : IngestSurface.Unknown),
            ],
            Verdict = new ClassificationVerdict
            {
                Category = StoredNames.Categories[reader.GetString(5)],
                Strength = StoredNames.Strengths[reader.GetString(6)],
                RulesetVersion = new RulesetVersion(
                    reader.GetFieldValue<ushort>(7),
                    reader.GetFieldValue<ushort>(8)),
                Supporting = [.. evidence.Where(entry => entry.Supporting).Select(entry => entry.Signal)],
                Contradicting = [.. evidence.Where(entry => !entry.Supporting).Select(entry => entry.Signal)],
            },
            Context = Established(reader, JudgedContextColumn),
            EntryPath = reader.GetString(EntryPathColumn),
        };
    }

    /// <summary>
    /// Rebuilds the evidence list from the parallel arrays it is stored as.
    /// </summary>
    /// <remarks>
    /// Read back as signals rather than as sentences, because the sentence is produced from the
    /// message catalogue in the reader's language. A stored English string could not be shown to
    /// somebody reading in another one, and could not be corrected without rewriting history.
    /// </remarks>
    private static ImmutableArray<(Signal Signal, bool Supporting)> ToEvidence(ClickHouseDataReader reader)
    {
        var codes = reader.GetFieldValue<string[]>(9);
        var directions = reader.GetFieldValue<string[]>(10);
        var weights = reader.GetFieldValue<byte[]>(11);
        var supporting = reader.GetFieldValue<bool[]>(12);
        var parameters = reader.GetFieldValue<Dictionary<string, string>[]>(13);

        var evidence = ImmutableArray.CreateBuilder<(Signal, bool)>(codes.Length);

        for (var index = 0; index < codes.Length; index++)
        {
            evidence.Add((
                new Signal
                {
                    Code = codes[index],
                    Direction = StoredNames.Directions[directions[index]],
                    Weight = weights[index],
                    Parameters = parameters[index].ToFrozenDictionary(StringComparer.Ordinal),
                },
                supporting[index]));
        }

        return evidence.DrainToImmutable();
    }

    /// <inheritdoc />
    public Task<VisitFacets> GetSiteVisitFacetsAsync(
        TenantScope scope,
        SiteVisitFacetsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteVisitFacetsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteVisitFacetsQuery"/>.</summary>
    private static async Task<VisitFacets> ReadSiteVisitFacetsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var rows = new List<DetailRow>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new DetailRow(reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return Sorted(rows);
    }

    /// <summary>
    /// Sorts the answer's rows back into a list per detail.
    /// </summary>
    /// <remarks>
    /// The statement reports all nine details down one column so that they can be counted in a
    /// single pass over the rebuild, and this is the other half of that arrangement. Every list
    /// keeps the order the statement put the rows in, which is commonest first. A row naming a
    /// detail this build does not know belongs to no list and is left out, on the same terms as
    /// every other value read back from the store: a row written by a later release must not stop
    /// an earlier one showing what it does understand.
    /// </remarks>
    /// <param name="rows">Every row the answer held.</param>
    /// <returns>What each detail offered.</returns>
    private static VisitFacets Sorted(List<DetailRow> rows) =>
        new()
        {
            Devices =
            [
                .. Of(rows, JudgedVisitDetails.Device)
                    .Select(row => new VisitDetailCount<DeviceClass>(AsDevice(row.Value), row.Visits)),
            ],
            SourceKinds =
            [
                .. Of(rows, JudgedVisitDetails.SourceKind)
                    .Select(row => new VisitDetailCount<SourceChannel>(SendingSites.KindOf(row.Value), row.Visits)),
            ],
            Browsers = AsText(rows, JudgedVisitDetails.Browser),
            OperatingSystems = AsText(rows, JudgedVisitDetails.System),
            Countries = AsText(rows, JudgedVisitDetails.Country),
            Towns = AsText(rows, JudgedVisitDetails.Town),
            Networks = AsText(rows, JudgedVisitDetails.Network),
            Sources = AsText(rows, JudgedVisitDetails.Source),
            EntryPages = AsText(rows, JudgedVisitDetails.EntryPage),
        };

    /// <summary>Every row belonging to one detail, in the order the statement returned them.</summary>
    /// <param name="rows">Every row the answer held.</param>
    /// <param name="detail">Which detail.</param>
    /// <returns>Its rows.</returns>
    private static IEnumerable<DetailRow> Of(List<DetailRow> rows, string detail) =>
        rows.Where(row => string.Equals(row.Detail, detail, StringComparison.Ordinal));

    /// <summary>
    /// One detail's values, kept as the store spells them.
    /// </summary>
    /// <remarks>
    /// Seven of the nine are open sets — a browser's name, a town, a page's address — so there is
    /// no vocabulary to translate them into and the empty text stays a value, meaning the visits
    /// nothing was established about.
    /// </remarks>
    /// <param name="rows">Every row the answer held.</param>
    /// <param name="detail">Which detail.</param>
    /// <returns>Its values, commonest first.</returns>
    private static ImmutableArray<VisitDetailCount<string>> AsText(List<DetailRow> rows, string detail) =>
        [.. Of(rows, detail).Select(row => new VisitDetailCount<string>(row.Value, row.Visits))];

    /// <summary>
    /// Reads a kind of device back.
    /// </summary>
    /// <remarks>
    /// Anything the vocabulary does not hold reads as unrecognised rather than as a failure, and
    /// what nothing established is stored as an empty text — so both arrive here as the same
    /// answer, which is the honest one.
    /// </remarks>
    /// <param name="stored">What the store holds.</param>
    /// <returns>The kind of device.</returns>
    private static DeviceClass AsDevice(string stored) =>
        StoredNames.DeviceClasses.TryGetValue(stored, out var device) ? device : DeviceClass.Unknown;

    /// <summary>
    /// One row of a facets answer, before it is sorted into the detail it belongs to.
    /// </summary>
    /// <param name="Detail">Which detail the value belongs to.</param>
    /// <param name="Value">The value, as the store holds it.</param>
    /// <param name="Visits">How many of the window's judged visits held it.</param>
    private readonly record struct DetailRow(string Detail, string Value, long Visits);

    /// <inheritdoc />
    /// <remarks>
    /// The statement returns one row per campaign and conclusion, the campaigns in their places and
    /// the visits that named none after them, so the rows are read as runs: a change of campaign
    /// closes the run before it. Whether a row named no campaign is the statement's answer rather
    /// than a reading of its names, so a network a later release stores under a name this one does
    /// not know still stands for a campaign of its own.
    /// </remarks>
    public Task<SiteCampaigns> GetSiteCampaignsAsync(
        TenantScope scope,
        SiteCampaignsQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadSiteCampaignsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteCampaignsQuery"/>.</summary>
    private static async Task<SiteCampaigns> ReadSiteCampaignsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var campaigns = ImmutableArray.CreateBuilder<CampaignVisits>();
        var unattributed = ImmutableArray.CreateBuilder<CategoryVisits>();
        var verdicts = ImmutableArray.CreateBuilder<CategoryVisits>();
        Campaign? current = null;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var verdict = new CategoryVisits(StoredNames.Categories[reader.GetString(4)], reader.GetInt64(5));

            if (reader.GetByte(6) == 1)
            {
                unattributed.Add(verdict);
                continue;
            }

            var campaign = CampaignOf(reader);

            if (current is not null && current != campaign)
            {
                campaigns.Add(new CampaignVisits(current, verdicts.DrainToImmutable()));
            }

            current = campaign;
            verdicts.Add(verdict);
        }

        if (current is not null)
        {
            campaigns.Add(new CampaignVisits(current, verdicts.DrainToImmutable()));
        }

        return new SiteCampaigns(campaigns.DrainToImmutable(), unattributed.DrainToImmutable());
    }

    /// <summary>
    /// Reads the campaign a row names.
    /// </summary>
    /// <remarks>
    /// An empty name is a name the link did not give, and a network this build does not know reads
    /// as none rather than as a failure: a row written by a later release must not stop an earlier
    /// one showing the campaigns it does understand.
    /// </remarks>
    /// <param name="reader">The open row.</param>
    /// <returns>The campaign.</returns>
    private static Campaign CampaignOf(ClickHouseDataReader reader) =>
        new()
        {
            Source = Named(reader.GetString(0)),
            Medium = Named(reader.GetString(1)),
            Name = Named(reader.GetString(2)),
            Network = StoredNames.AdNetworks.TryGetValue(reader.GetString(3), out var network) ? network : null,
        };

    /// <summary>Reads a name the store holds as empty where there was none.</summary>
    /// <param name="stored">What the store holds.</param>
    /// <returns>The name, or <see langword="null"/>.</returns>
    private static string? Named(string stored) => stored.Length == 0 ? null : stored;

    /// <inheritdoc />
    public Task<LiveVisitors> GetSiteLiveVisitorsAsync(
        TenantScope scope,
        SiteLiveVisitorsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteLiveVisitorsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteLiveVisitorsQuery"/>.</summary>
    private static async Task<LiveVisitors> ReadSiteLiveVisitorsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var visitors = ImmutableArray.CreateBuilder<LiveVisitor>();
        var seen = 0;
        var arrivals = LiveArrivals.None;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // Counted over every group the window produced and repeated on each row, so the first
            // says how busy the site is, and how each kind of site sent its visitors, rather than how
            // long its own list was allowed to be. A window holding nobody returns no row, and
            // nought is then the honest answer for every one of them.
            if (visitors.Count == 0)
            {
                seen = SeenIn(reader);
                arrivals = ArrivalsIn(reader);
            }

            visitors.Add(Present(reader));
        }

        return new LiveVisitors(seen, arrivals, visitors.DrainToImmutable());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<LiveMinute>> GetSiteLiveActivityAsync(
        TenantScope scope,
        SiteLiveActivityQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteLiveActivityAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteLiveActivityQuery"/>.</summary>
    private static async Task<IReadOnlyList<LiveMinute>> ReadSiteLiveActivityAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var minutes = new List<LiveMinute>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            minutes.Add(new LiveMinute(
                reader.GetDateTimeOffset(0),
                reader.GetInt64(1),
                new LivePagesSentBy(reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5))));
        }

        return minutes;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<LivePage>> GetSiteLivePagesAsync(
        TenantScope scope,
        SiteLivePagesQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteLivePagesAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteLivePagesQuery"/>.</summary>
    private static async Task<IReadOnlyList<LivePage>> ReadSiteLivePagesAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var pages = new List<LivePage>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pages.Add(new LivePage(reader.GetString(0), reader.GetInt64(1)));
        }

        return pages;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The statement opens with the same ten columns the visit reconstruction opens with, in the
    /// same order and carrying the same "not observed" of minus one, so one visitor being watched
    /// now and one visit that finished last week are read back by the same two helpers. What it
    /// does not carry is any account of who the visitor is: that travelled with the row this was
    /// opened from.
    /// </remarks>
    public Task<IReadOnlyList<VisitStep>> GetSiteLiveTrailAsync(
        TenantScope scope,
        SiteLiveTrailQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadSiteLiveTrailAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="SiteLiveTrailQuery"/>.</summary>
    private static async Task<IReadOnlyList<VisitStep>> ReadSiteLiveTrailAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var steps = new List<VisitStep>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            steps.Add(new VisitStep(
                reader.GetDateTimeOffset(0),
                reader.GetString(2),
                Observed(reader.GetInt16(3)),
                Observed(reader.GetInt32(4)),
                Observed(reader.GetInt16(5)),
                reader.GetByte(1) == 1 ? Operated(reader) : null));
        }

        return steps;
    }

    /// <summary>
    /// Turns one row of a live reading into the two accounts of a visitor it carries.
    /// </summary>
    /// <remarks>
    /// Everything three-state stays three-state across the boundary, exactly as it does when a visit
    /// is rebuilt for the engine: a visitor nobody could watch for pointer activity arrives with that
    /// reading absent rather than false, because the difference between "nobody touched anything" and
    /// "nothing was watching" is the difference between evidence and the absence of it.
    /// </remarks>
    /// <param name="reader">The open row.</param>
    /// <returns>The visitor.</returns>
    private static LiveVisitor Present(ClickHouseDataReader reader) => new(
        reader.GetString(Column.VisitorKey),
        new SessionEvidence
        {
            // The visitor rather than a visit, because this reading has no visit boundaries in it.
            SessionKey = reader.GetString(Column.VisitorKey),
            StartedAt = reader.GetDateTimeOffset(Column.FirstSeen),
            EndedAt = reader.GetDateTimeOffset(Column.LastSeen),
            PageCount = (int)reader.GetFieldValue<uint>(Column.PageCount),
            Requests = Asked(reader.GetFieldValue<Tuple<long, string, short?>[]>(Column.Requests)),
            Surfaces = Watching(reader.GetFieldValue<string[]>(Column.Surfaces)),
            UserAgent = NothingIfEmpty(reader.GetString(Column.UserAgent)),
            Language = NothingIfEmpty(reader.GetString(Column.Language)),
            ViewportWidth = Measured<int>(reader, Column.ViewportWidth),
            EngagedMs = Attention(reader),
            MaxScrollDepthPercent = Measured<byte>(reader, Column.MaxScrollDepthPercent),
            HadPointerInteraction = Watched(reader, Column.PointerObserved, Column.PointerSeen),
            HadKeyboardInteraction = Watched(reader, Column.KeyboardObserved, Column.KeyboardSeen),
            DeclaredWebDriver = Watched(reader, Column.WebDriverObserved, Column.WebDriverSeen),
            AutonomousSystem = reader.GetFieldValue<uint>(Column.AutonomousSystem),
            NetworkOwner = NothingIfEmpty(reader.GetString(Column.NetworkOwner)),
            ConfirmedOperator = NothingIfEmpty(reader.GetString(Column.ConfirmedOperator)),

            // The column the row's own "came from" is read from, so what the visitor is judged on
            // and what the screen says sent them are one answer.
            SentBy = SendingSites.KindOf(reader.GetString(Column.SourceKind)),
        },
        new VisitContext(
            reader.GetString(Column.SendingSite),
            SendingSites.KindOf(reader.GetString(Column.SourceKind)),
            reader.GetString(Column.Country),
            reader.GetString(Column.Town),
            reader.GetString(Column.Network),
            AsDevice(reader.GetString(Column.Device)),
            reader.GetString(Column.Browser),
            reader.GetString(Column.System)),
        reader.GetByte(Column.SeenArriving) == 1,
        reader.GetString(Column.CurrentPath),
        reader.GetString(Column.ConfirmedOperator),
        reader.GetFieldValue<uint>(Column.AutonomousSystem));

    /// <summary>How many visitors the window held, which every row of the answer repeats.</summary>
    private static int SeenIn(ClickHouseDataReader reader) =>
        (int)reader.GetFieldValue<uint>(Column.VisitorsSeen);

    /// <summary>
    /// How many of the visitors the window held each kind of site sent, which every row of the
    /// answer repeats.
    /// </summary>
    private static LiveArrivals ArrivalsIn(ClickHouseDataReader reader) => new(
        (int)reader.GetFieldValue<uint>(Column.SentBySearch),
        (int)reader.GetFieldValue<uint>(Column.SentByAssistant),
        (int)reader.GetFieldValue<uint>(Column.SentBySocial),
        (int)reader.GetFieldValue<uint>(Column.SentByLink));

    /// <summary>Turns the pages a visitor was on into what the engine reads them as.</summary>
    private static ImmutableArray<ObservedRequest> Asked(Tuple<long, string, short?>[] rows) =>
    [
        .. rows.Select(row => new ObservedRequest(
            DateTimeOffset.FromUnixTimeMilliseconds(row.Item1),
            row.Item2,
            row.Item3)),
    ];

    /// <summary>
    /// Maps stored surface names back onto the enumeration.
    /// </summary>
    /// <remarks>
    /// A name this build has never heard of comes back as unattributed rather than throwing. Rows
    /// outlive the code that wrote them, and refusing to say who is on a site because one report was
    /// recorded by a newer build would be a worse answer than answering without knowing which
    /// surface saw it.
    /// </remarks>
    private static ImmutableArray<IngestSurface> Watching(string[] names) =>
    [
        .. names.Select(name =>
            StoredNames.Surfaces.TryGetValue(name, out var surface) ? surface : IngestSurface.Unknown),
    ];

    /// <summary>
    /// Resolves a reading that some surfaces can take and others cannot.
    /// </summary>
    /// <param name="reader">The open row.</param>
    /// <param name="observedColumn">How many reports could take the reading.</param>
    /// <param name="seenColumn">How many of those found something.</param>
    /// <returns>
    /// <see langword="null"/> when nothing was in a position to watch, which must never be weighed
    /// as evidence that nothing happened.
    /// </returns>
    private static bool? Watched(ClickHouseDataReader reader, int observedColumn, int seenColumn) =>
        reader.GetFieldValue<uint>(observedColumn) == 0
            ? null
            : reader.GetFieldValue<uint>(seenColumn) > 0;

    /// <summary>
    /// Totals the time the pages were in front of somebody.
    /// </summary>
    /// <remarks>
    /// Held to what the reading can express rather than trusted. The collector accepts an
    /// implausible engaged time on purpose — a report that does not add up is itself evidence about
    /// what produced it — but a visitor who sends a hundred of them would otherwise overflow the
    /// total and hand the engine a negative one, which no detector is built to read.
    /// </remarks>
    /// <param name="reader">The open row.</param>
    /// <returns>The total, or <see langword="null"/> when nothing measured any.</returns>
    private static int? Attention(ClickHouseDataReader reader)
    {
        var total = Measured<long>(reader, Column.EngagedMs);

        return total is null ? null : (int)Math.Clamp(total.Value, 0, int.MaxValue);
    }

    private static T? Measured<T>(ClickHouseDataReader reader, int column)
        where T : struct =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<T>(column);

    /// <inheritdoc />
    /// <remarks>
    /// When this installation began keeping months is asked after the turn is given back: it is a
    /// reading of a single row, remembered once it is known, and not part of the question.
    /// </remarks>
    public async Task<KeptMonths> GetKeptMonthsAsync(
        TenantScope scope,
        KeptMonthsQuery query,
        CancellationToken cancellationToken)
    {
        var kept = await ReadAsync(
                scope,
                AnalyticsSqlCompiler.Compile(scope, query),
                ReadKeptMonthsAsync,
                cancellationToken)
            .ConfigureAwait(false);

        return kept with { KeepingSince = await origin.SinceAsync(cancellationToken).ConfigureAwait(false) };
    }

    /// <summary>Reads the answer to <see cref="KeptMonthsQuery"/>.</summary>
    private static async Task<KeptMonths> ReadKeptMonthsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var months = ImmutableArray.CreateBuilder<RecordedMonth>();
        DateOnly? firstReportDay = null;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            firstReportDay = KeptRows.DayOrNothing(reader, KeptRows.FirstReportDay);
            months.Add(new RecordedMonth(
                KeptRows.Day(reader, KeptRows.Month),
                reader.GetDateTimeOffset(KeptRows.Begins),
                reader.GetDateTimeOffset(KeptRows.YearBegins),
                reader.GetDateTimeOffset(KeptRows.Ends),
                KeptRows.WasKept(reader) ? KeptOf(reader) : null));
        }

        return new KeptMonths(firstReportDay, months.DrainToImmutable());
    }

    /// <summary>
    /// What was kept of one month, from the columns a question about a website's months reads.
    /// </summary>
    /// <param name="reader">The reader, on the month's row.</param>
    /// <returns>The kept figures.</returns>
    private static KeptFigures KeptOf(ClickHouseDataReader reader)
    {
        var at = KeptRows.FirstKept;
        var categories = reader.GetFieldValue<string[]>(at + 10);
        var visits = reader.GetFieldValue<ulong[]>(at + 11);
        var pageViews = reader.GetFieldValue<ulong[]>(at + 12);

        return new KeptFigures(
            new TimeRange(reader.GetDateTimeOffset(at), reader.GetDateTimeOffset(at + 1)),
            KeptRows.DayOrNothing(reader, at + 2),
            reader.GetByte(at + 3),
            new MonthFigures(
                (long)reader.GetFieldValue<ulong>(at + 4),
                (long)reader.GetFieldValue<ulong>(at + 5),
                KeptRows.DayOrNothing(reader, at + 6),
                (long)reader.GetFieldValue<ulong>(at + 7),
                KeptRows.HourOrNothing(reader, at + 14),
                (long)reader.GetFieldValue<ulong>(at + 16),
                Signed(reader.GetFieldValue<ulong[]>(at + 8)),
                Signed(reader.GetFieldValue<ulong[]>(at + 9))),
            [
                .. categories.Select((name, index) =>
                    new VerdictTally(StoredNames.Categories[name], (long)visits[index], (long)pageViews[index])),
            ],
            reader.GetDateTimeOffset(at + 13));
    }

    private static ImmutableArray<long> Signed(ulong[] values) => [.. values.Select(value => (long)value)];

    /// <inheritdoc />
    /// <remarks>
    /// One statement however many posts a website lists: the store counts every path a page was delivered
    /// at over the window, and the posts' rows are kept as they arrive
    /// (<see cref="PostViewsStatement.ReadAsync"/>), so no post's path is ever sent to it.
    /// </remarks>
    public Task<ImmutableArray<PathViews>> GetPostViewsAsync(
        TenantScope scope,
        PostViewsQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(
            scope,
            query,
            query.Range,
            (reader, token) => PostViewsStatement.ReadAsync(reader, query.Paths, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<ImmutableArray<DateOnly>> GetKeptPostMonthsAsync(
        TenantScope scope,
        KeptPostMonthsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadKeptPostMonthsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="KeptPostMonthsQuery"/>.</summary>
    private static async Task<ImmutableArray<DateOnly>> ReadKeptPostMonthsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var months = ImmutableArray.CreateBuilder<DateOnly>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            months.Add(KeptRows.Day(reader, 0));
        }

        return months.DrainToImmutable();
    }

    /// <inheritdoc />
    public Task<ImmutableArray<PathViews>> GetKeptPostViewsAsync(
        TenantScope scope,
        KeptPostViewsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadKeptPostViewsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="KeptPostViewsQuery"/>.</summary>
    private static async Task<ImmutableArray<PathViews>> ReadKeptPostViewsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var counted = ImmutableArray.CreateBuilder<PathViews>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            counted.Add(new PathViews(reader.GetString(0), reader.GetInt64(1)));
        }

        return counted.DrainToImmutable();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TimeSeriesPoint>> GetPostSeriesAsync(
        TenantScope scope,
        PostSeriesQuery query,
        CancellationToken cancellationToken) =>
        ReadKeptAsync(scope, query, query.Range, ReadPointsAsync, cancellationToken);

    /// <inheritdoc />
    public Task<ImmutableArray<KeptMonthOfPost>> GetKeptMonthsOfPostAsync(
        TenantScope scope,
        KeptMonthsOfPostQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadKeptMonthsOfPostAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="KeptMonthsOfPostQuery"/>.</summary>
    private static async Task<ImmutableArray<KeptMonthOfPost>> ReadKeptMonthsOfPostAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var months = ImmutableArray.CreateBuilder<KeptMonthOfPost>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            months.Add(new KeptMonthOfPost(
                KeptRows.Day(reader, 0),
                reader.GetInt64(1),
                reader.GetByte(2) == 1,
                reader.GetDateTimeOffset(3),
                new TimeRange(reader.GetDateTimeOffset(4), reader.GetDateTimeOffset(5)),
                reader.GetDateTimeOffset(6)));
        }

        return months.DrainToImmutable();
    }

    /// <inheritdoc />
    public Task<ImmutableArray<MonthOfPages>> GetKeptPageMonthsAsync(
        TenantScope scope,
        KeptPageMonthsQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(scope, AnalyticsSqlCompiler.Compile(scope, query), ReadKeptPageMonthsAsync, cancellationToken);

    /// <summary>Reads the answer to <see cref="KeptPageMonthsQuery"/>.</summary>
    private static async Task<ImmutableArray<MonthOfPages>> ReadKeptPageMonthsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var months = ImmutableArray.CreateBuilder<MonthOfPages>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            months.Add(new MonthOfPages(KeptRows.Day(reader, 0), reader.GetByte(1) == 1, reader.GetByte(2) == 1));
        }

        return months.DrainToImmutable();
    }

    /// <inheritdoc />
    /// <remarks>
    /// One row comes back whatever the slice: how many pages match, how often the most viewed of them was
    /// viewed, and the slice itself, most viewed first, each page as its views made negative and its path. The
    /// store gathers the most viewed only as far as the end of the slice — never more than
    /// <see cref="AllPagesQuery.MostListed"/> — and hands back only the slice, so a slice further along than
    /// they reach has nothing in it and still says how many match and how often the most viewed was viewed.
    /// </remarks>
    public Task<AllPagesSlice> GetAllPagesAsync(
        TenantScope scope,
        AllPagesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        return ReadKeptAsync(
            scope,
            query,
            new TimeRange(query.LiveFrom, query.Range.To),
            ReadAllPagesAsync,
            cancellationToken);
    }

    /// <summary>Reads the answer to <see cref="AllPagesQuery"/>.</summary>
    private static async Task<AllPagesSlice> ReadAllPagesAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        // An aggregate with no grouping always produces exactly one row, including where no page
        // matches, where it produces nought and gathers nothing.
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new AllPagesSlice(0, 0, []);
        }

        var matching = reader.GetInt64(0);
        var mostPageViews = reader.GetInt64(1);
        var shown = await reader
            .GetFieldValueAsync<Tuple<long, string>[]>(2, cancellationToken)
            .ConfigureAwait(false);

        return new AllPagesSlice(
            matching,
            mostPageViews,
            [.. shown.Select(page => new PathViews(page.Item2, -page.Item1))]);
    }

    /// <summary>
    /// Reads a series: one bucket a row, where it begins and what it counted.
    /// </summary>
    /// <param name="reader">The answer to a question about a series.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The buckets, in the order the statement hands them back.</returns>
    private static async Task<IReadOnlyList<TimeSeriesPoint>> ReadPointsAsync(
        ClickHouseDataReader reader,
        CancellationToken cancellationToken)
    {
        var points = new List<TimeSeriesPoint>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            points.Add(new TimeSeriesPoint(reader.GetDateTimeOffset(0), reader.GetInt64(1)));
        }

        return points;
    }

    /// <summary>
    /// Asks the store one question on its turn, and reads the whole answer before the turn is given
    /// back.
    /// </summary>
    /// <remarks>
    /// The answer is read inside the turn rather than only asked for, because the store holds a
    /// question's memory until its last row is sent and can still turn it away while sending. A
    /// question turned away is asked again whole, so nothing half-read ever reaches a screen.
    /// </remarks>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="scope">Whose question it is; the account's turns are the ones it waits for.</param>
    /// <param name="statement">The question, compiled.</param>
    /// <param name="read">Reads the answer to the end.</param>
    /// <param name="cancellationToken">Cancelled when the reader leaves.</param>
    /// <param name="question">Which question it is, for the log: the name of the method asking it.</param>
    /// <returns>The answer.</returns>
    private Task<T> ReadAsync<T>(
        TenantScope scope,
        CompiledStatement statement,
        Func<ClickHouseDataReader, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken,
        [CallerMemberName] string question = "") =>
        gate.ReadAsync(
            scope.OrganizationId,
            question,
            async token =>
            {
                await using var reader = await ExecuteAsync(statement, token).ConfigureAwait(false);

                return await read(reader, token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Runs a question that counts a window's reports, or the visits that began in it, on one turn at
    /// the store: first which of the window's days may be read from kept rows, then the question,
    /// compiled to read them.
    /// </summary>
    /// <remarks>
    /// Both on one turn, so the question reads the generations it was told to read while they are
    /// certain to be there: a generation replaced by a day worked out again is cleared only once every
    /// question that could have been told of it has long finished. A turn the store refuses and the gate
    /// asks again for reads the coverage again too.
    /// </remarks>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="scope">The authorisation decision the question is bound to.</param>
    /// <param name="query">The question.</param>
    /// <param name="range">The window it counts.</param>
    /// <param name="read">Reads the answer from the question's rows.</param>
    /// <param name="cancellationToken">Ends the wait or the reading.</param>
    /// <param name="question">The screen's question, named for the gate's records.</param>
    /// <returns>The answer.</returns>
    private Task<T> ReadKeptAsync<T>(
        TenantScope scope,
        AnalyticsQuery query,
        TimeRange range,
        Func<ClickHouseDataReader, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken,
        [CallerMemberName] string question = "") =>
        gate.ReadAsync(
            scope.OrganizationId,
            question,
            async token =>
            {
                var coverage = await CoverageAsync(scope.SiteId, range, token).ConfigureAwait(false);

                await using var reader = await ExecuteAsync(AnalyticsSqlCompiler.Compile(scope, query, coverage), token)
                    .ConfigureAwait(false);

                return await read(reader, token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Reads which of a window's days may be counted from kept rows.
    /// </summary>
    /// <remarks>
    /// Nothing is read from kept rows while keeping is switched off: nothing then keeps the kept days in
    /// step with the reports beneath them, so a report deleted since its day was kept would go on being
    /// counted.
    /// </remarks>
    /// <param name="siteId">The website.</param>
    /// <param name="range">The window.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The coverage.</returns>
    private async Task<KeptCoverage> CoverageAsync(Guid siteId, TimeRange range, CancellationToken cancellationToken)
    {
        if (!keeping.Value.Enabled)
        {
            return KeptCoverage.Nothing;
        }

        var statement = KeepingSqlCompiler.CompileCoverage(
            siteId,
            range,
            KeepingSqlCompiler.Fingerprint(classification.Value.IdleTimeout));

        await using var reader = await ExecuteAsync(statement, cancellationToken).ConfigureAwait(false);

        var generations = new Dictionary<DateOnly, Guid>();
        DateOnly? firstReportDay = null;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            generations[KeptRows.Day(reader, 0)] = reader.GetGuid(1);
            firstReportDay = KeptRows.DayOrNothing(reader, 2);
        }

        return new KeptCoverage(generations, firstReportDay);
    }

    private async Task<ClickHouseDataReader> ExecuteAsync(
        CompiledStatement statement,
        CancellationToken cancellationToken)
    {
        var parameters = new ClickHouseParameterCollection();

        foreach (var parameter in statement.Parameters)
        {
            parameters.AddParameter(parameter.Name, parameter.Value);
        }

        return await client.ExecuteReaderAsync(statement.Sql, parameters, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}
