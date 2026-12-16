using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Telemetry;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Writes the statements that keep a website's reports with whose each was and its place in its visit
/// worked out, a UTC day at a time.
/// </summary>
/// <remarks>
/// <para>
/// The fourth compiler in this project, and like <see cref="ConsolidationSqlCompiler"/> it works on a
/// website it was handed rather than one a caller named: the website comes from the control plane, so
/// nothing here takes an authorisation decision and nothing reachable from a request may use it.
/// </para>
/// <para>
/// A day is worked out from exactly the fragments every screen works a stretch out from —
/// <see cref="ReconciledEvents.Reconciliation"/> and <see cref="VisitGrouping"/> — over the reports of a
/// whole visit either side of it and the half hour that settles whose each of those was, which is
/// everything that decides any visit beginning on it (<see cref="DaysToKeep"/> says why). Each report is
/// kept under the UTC day its visit began, or under its own day where it belongs to no visit, so the rows
/// a working-out keeps are the rows any working-out of the same days keeps.
/// </para>
/// <para>
/// The statements that read reports end by asking the store for one thread and ten minutes at most, on
/// the terms the counting of a month does: they run in the background beside the screens people are
/// reading, which matter more than how soon a day is kept.
/// </para>
/// </remarks>
public static class KeepingSqlCompiler
{
    /// <summary>Where the worked-out reports are kept.</summary>
    internal const string RowsTable = "reconciled_events";

    /// <summary>Where each kept day is recorded.</summary>
    internal const string DaysTable = "reconciled_days";

    /// <summary>What the statements that read reports ask of the store, ahead of anything a person is reading.</summary>
    private const string Restraint = "SETTINGS max_threads = 1, max_execution_time = 600";

    /// <summary>Placeholder the generation a working-out writes binds to.</summary>
    private const string GenerationParameter = "generation";

    /// <summary>Placeholder the idle timeout binds to.</summary>
    private const string IdleParameter = "idle_seconds";

    /// <summary>Placeholder the days of the generations being cleared bind to.</summary>
    private const string ClearedDaysParameter = "cleared_days";

    /// <summary>Placeholder the generations being cleared bind to.</summary>
    private const string ClearedGenerationsParameter = "cleared_generations";

    /// <summary>Placeholder the fingerprint of the running build binds to.</summary>
    private const string FingerprintParameter = "fingerprint";

    /// <summary>Each idle timeout's fingerprint, worked out once.</summary>
    private static readonly ConcurrentDictionary<TimeSpan, string> Fingerprints = new();

    /// <summary>
    /// The columns of <c>events</c> a working-out reads, and so the ones a tally of the reports it reads
    /// hashes.
    /// </summary>
    /// <remarks>
    /// Every column a screen counts from, and the one identity is settled by. A correction to any of them
    /// changes the tally, and so works the day out again.
    /// </remarks>
    public static readonly ImmutableArray<string> Read =
    [
        "event_id",
        "server_ts",
        "kind",
        "surface",
        "visitor_key",
        "correlation_id",
        "path",
        "referrer",
        "referrer_domain",
        "campaign_source",
        "campaign_medium",
        "campaign_name",
        "ad_network",
        "country_code",
        "city",
        "autonomous_system",
        "network_owner",
        "device_class",
        "browser_family",
        "operating_system",
        "engaged_ms",
        "scroll_depth_percent",
        "had_pointer_interaction",
        "had_keyboard_interaction",
    ];

    /// <summary>
    /// The columns of a kept row and what each is written from, in the table's own order.
    /// </summary>
    /// <remarks>
    /// Every column read but the identifier identity is settled by, which nothing after the settling
    /// needs, followed by the row's place in its visit.
    /// </remarks>
    public static readonly ImmutableArray<(string Column, string Value)> Kept =
    [
        ("site_id", "{site_id:UUID}"),
        ("owned_day", "toDate(ifNull(visit_started_at, server_ts))"),
        ("generation", $"{{{GenerationParameter}:UUID}}"),
        .. Read.Where(column => column != "correlation_id").Select(column => (column, column)),
        ("visit_started_at", "visit_started_at"),
        ("opens_page", "opens_page"),
        ("is_second_sighting", "is_second_sighting"),
    ];

    /// <summary>
    /// The statement that works a stretch of days out and keeps it, without the settings it is sent with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reports are read from a whole visit and half an hour before the stretch's first day to a whole
    /// visit, an idle timeout and half an hour after its last, settled by
    /// <see cref="ReconciledEvents.Reconciliation"/>, and grouped into visits by <see cref="VisitGrouping"/>
    /// from just the columns that decide a visit. Each report then takes from its visit when the visit
    /// began — the first instant any report of it was made, which is the arrival that opened it — and the
    /// two marks the grouping gives it, and the reports kept are the ones the stretch's days own.
    /// </para>
    /// <para>
    /// A report the grouping leaves out — one with no visitor key, or one naming a page its visitor was
    /// never seen arriving at — is kept as well, under its own day and in no visit: a screen counts it
    /// wherever it counts reports rather than visits.
    /// </para>
    /// <para>
    /// The settled reports are read twice, once to group them and once to keep them, because the store
    /// works a common table expression out again wherever it is named. The stretch is a few days of one
    /// website, and the second reading is the price of keeping every report in one statement without
    /// writing a second definition of a visit.
    /// </para>
    /// <para>
    /// The two readings are matched report for report, by the report's identifier and its place among the
    /// reports stored under that identifier, in the order of a hash of everything read. Nothing writes a
    /// report twice, but nothing in the store forbids it; numbered this way, each copy takes the place the
    /// grouping gave that same copy, and a report is kept exactly as often as it is stored, which is as
    /// often as every screen counts it.
    /// </para>
    /// </remarks>
    internal static string KeepingStatement { get; } = Keeping();

    /// <summary>
    /// The statement that tallies the reports each day's working-out reads, without the settings it is
    /// sent with.
    /// </summary>
    /// <remarks>
    /// Each report is tallied under every day whose working-out reads it — the days from a whole visit,
    /// an idle timeout and half an hour before it to a whole visit and half an hour after it — so a day's
    /// tally is exactly the reports the statement above reads for that day, however its stretch was drawn.
    /// </remarks>
    internal static string TallyStatement { get; } = Tally();

    /// <summary>The columns read, as the tuple a report's hash is taken over.</summary>
    private static string Hashed => string.Join(", ", Read);

    /// <summary>
    /// How this build works a day out, for an idle timeout: the SHA-256 of the two statements a day is
    /// worked out and tallied by, and of the two lengths they are bound with.
    /// </summary>
    /// <remarks>
    /// A build which changes either statement, or an installation whose idle timeout changes, works every
    /// day out again rather than reading days worked out another way — and every screen reads a day's
    /// rows only where its record carries this, so until then the day is worked out from its reports.
    /// </remarks>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <returns>The fingerprint, as lower-case hexadecimal.</returns>
    public static string Fingerprint(TimeSpan idleTimeout) => Fingerprints.GetOrAdd(idleTimeout, Fingerprinted);

    /// <summary>
    /// How far either side of a report what decides whose it was arrives, in seconds: a literal in the
    /// statements, as <see cref="EchoedDeliveries"/> has every statement that settles identity write it.
    /// </summary>
    internal static string Settled =>
        ((long)EchoedDeliveries.Settled.TotalSeconds).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Compiles the reading of the UTC day of the oldest report held for a website.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileFirstReport(Guid siteId) =>
        new(
            """
            SELECT toDate(minOrNull(server_ts)) AS first_day
            FROM events
            WHERE site_id = {site_id:UUID}
            """,
            [new QueryParameter(StatementBindings.SiteId, siteId)]);

    /// <summary>
    /// Compiles the reading of the newest record of every day kept for a website.
    /// </summary>
    /// <remarks>
    /// The newest is the one written last; two written in the same millisecond are told apart by their
    /// generations, so every reader of the records takes the same one.
    /// </remarks>
    /// <param name="siteId">The website.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileKeptDays(Guid siteId) =>
        new(
            $$"""
            SELECT
                day,
                newest.1 AS kept_generation,
                newest.2 AS kept_fingerprint,
                newest.3 AS kept_reports,
                newest.4 AS kept_checksum,
                newest.5 AS recorded_at
            FROM
            (
                SELECT
                    day,
                    argMax((generation, fingerprint, reports, checksum, kept_at), (kept_at, generation)) AS newest
                FROM {{DaysTable}}
                WHERE site_id = {site_id:UUID}
                GROUP BY day
            )
            ORDER BY day
            """,
            [new QueryParameter(StatementBindings.SiteId, siteId)]);

    /// <summary>
    /// Compiles the reading of which days a screen may count a stretch from kept rows: the generation of
    /// each day whose newest record the running build wrote, and the day of the oldest report held.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The days read run from two before the stretch's first day to its last, because a report can belong
    /// to a visit that began up to two days before the day it arrived on: a visit is a visitor key's, every
    /// report under a key arrived on one day, and a report from a website's own server given to the
    /// browser that answered it lies at most half an hour beyond either end of that day.
    /// </para>
    /// <para>
    /// A day before the oldest report held has nothing to read, and the oldest report comes back on every
    /// row so that the screen can tell such a day from one nothing has been kept of yet. Where no day is
    /// kept no row comes back, and the stretch is counted from its reports whatever their age.
    /// </para>
    /// <para>
    /// Asked on a screen's turn, beside the question it is asked for, and bound by the store's own
    /// records rather than by anything the question said; so it binds the website from the
    /// authorisation decision, as every statement a screen asks does.
    /// </para>
    /// </remarks>
    /// <param name="siteId">The website.</param>
    /// <param name="range">The stretch the screen counts.</param>
    /// <param name="fingerprint">How the running build works a day out.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileCoverage(Guid siteId, TimeRange range, string fingerprint) =>
        new(
            $$"""
            SELECT
                day,
                newest.1 AS kept_generation,
                (
                    SELECT toDate(server_ts)
                    FROM events
                    WHERE site_id = {site_id:UUID}
                    ORDER BY server_ts
                    LIMIT 1
                ) AS first_report_day
            FROM
            (
                SELECT
                    day,
                    argMax((generation, fingerprint), (kept_at, generation)) AS newest
                FROM {{DaysTable}}
                WHERE site_id = {site_id:UUID}
                  AND day >= toDate(fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')) - 2
                  AND day <= toDate(fromUnixTimestamp64Milli({to_ms:Int64} - 1, 'UTC'))
                GROUP BY day
            )
            WHERE newest.2 = {{{FingerprintParameter}}:String}
            ORDER BY day
            """,
            [
                .. StatementBindings.Window(siteId, range),
                new QueryParameter(FingerprintParameter, fingerprint),
            ]);

    /// <summary>
    /// Compiles the tally of the reports each day of a stretch's working-out reads.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileTally(Guid siteId, DateOnly first, DateOnly last, TimeSpan idleTimeout) =>
        new(
            $"{TallyStatement}\n{Restraint}",
            [
                .. Stretch(siteId, first, last),
                StatementBindings.LongestVisit(),
                Idle(idleTimeout),
            ]);

    /// <summary>
    /// Compiles the working-out of a stretch of days, written as a new generation.
    /// </summary>
    /// <param name="stretch">The days.</param>
    /// <param name="generation">The generation the rows are written under.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileKeep(DayStretch stretch, Guid generation)
    {
        ArgumentNullException.ThrowIfNull(stretch);

        return new(
            $"{KeepingStatement}\n{Restraint}",
            [
                .. Stretch(stretch.SiteId, stretch.First, stretch.Last),
                StatementBindings.LongestVisit(),
                Idle(stretch.IdleTimeout),
                new QueryParameter(GenerationParameter, generation),
            ]);
    }

    /// <summary>
    /// Compiles the listing of every day and generation a website's kept rows were written under.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileGenerations(Guid siteId) =>
        new(
            $$"""
            SELECT
                owned_day,
                generation
            FROM {{RowsTable}}
            WHERE site_id = {site_id:UUID}
            GROUP BY owned_day, generation
            ORDER BY owned_day, generation
            """,
            [new QueryParameter(StatementBindings.SiteId, siteId)]);

    /// <summary>
    /// Compiles the deletion of the rows of some days' generations.
    /// </summary>
    /// <remarks>
    /// The lightweight form, as the removal of a website uses, for the reasons
    /// <see cref="ClickHouseTelemetryPurge"/> gives; and with the days and generations bound as two lists,
    /// so the statement names nothing it would have to read from another table while it runs.
    /// </remarks>
    /// <param name="siteId">The website.</param>
    /// <param name="generations">The days and generations whose rows go.</param>
    /// <returns>The statement and its bound values.</returns>
    public static CompiledStatement CompileClear(Guid siteId, ImmutableArray<KeptGeneration> generations) =>
        new(
            $$"""
            DELETE FROM {{RowsTable}}
            WHERE site_id = {site_id:UUID}
              AND has(
                  arrayZip(
                      arrayMap(text -> toDate(text), {{{ClearedDaysParameter}}:Array(String)}),
                      arrayMap(text -> toUUID(text), {{{ClearedGenerationsParameter}}:Array(String)})),
                  (owned_day, generation))
            """,
            [
                new QueryParameter(StatementBindings.SiteId, siteId),
                new QueryParameter(
                    ClearedDaysParameter,
                    generations.Select(rows => rows.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray()),
                new QueryParameter(
                    ClearedGenerationsParameter,
                    generations.Select(rows => rows.Generation.ToString("D", CultureInfo.InvariantCulture)).ToArray()),
            ]);

    /// <summary>
    /// The website, and the stretch from the first instant of its first day to the first instant after its
    /// last.
    /// </summary>
    private static QueryParameter[] Stretch(Guid siteId, DateOnly first, DateOnly last) =>
        StatementBindings.Window(siteId, new TimeRange(Midnight(first), Midnight(last.AddDays(1))));

    private static QueryParameter Idle(TimeSpan idleTimeout) => new(IdleParameter, (long)idleTimeout.TotalSeconds);

    private static string Fingerprinted(TimeSpan idleTimeout)
    {
        var described = string.Join(
            '\n',
            KeepingStatement,
            TallyStatement,
            Seconds(idleTimeout),
            Seconds(VisitorKeys.LongestVisit));

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(described)));
    }

    private static string Seconds(TimeSpan span) => ((long)span.TotalSeconds).ToString(CultureInfo.InvariantCulture);

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    private static string Keeping()
    {
        var into = string.Join(",\n    ", Kept.Select(column => column.Column));
        var values = string.Join(",\n    ", Kept.Select(column => column.Value == column.Column ? column.Column : $"{column.Value} AS {column.Column}"));
        var read = string.Join(",\n            ", Read);

        return $$"""
            INSERT INTO {{RowsTable}}
            (
                {{into}}
            )
            WITH
                windowed AS
                (
                    SELECT
                        {{read}},
                        row_number() OVER (PARTITION BY event_id ORDER BY cityHash64(({{Hashed}}))) AS copy_ordinal
                    FROM events
                    WHERE site_id = {site_id:UUID}
                      AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64} - ({longest_visit_seconds:Int64} + {{Settled}}) * 1000, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + ({longest_visit_seconds:Int64} + {{{IdleParameter}}:Int64} + {{Settled}}) * 1000, 'UTC')
                ),
                {{ReconciledEvents.Reconciliation}},
                visited AS
                (
                    SELECT
                        event_id,
                        copy_ordinal,
                        server_ts,
                        kind,
                        surface,
                        path,
                        visitor_key
                    FROM {{ReconciledEvents.Identified}}
                ),
                {{VisitGrouping.Of("visited", VisitGrouping.EveryVisitor)}},
                placed AS
                (
                    SELECT
                        event_id,
                        copy_ordinal,
                        toNullable(min(server_ts) OVER (PARTITION BY visitor_key, visit_ordinal)) AS visit_started_at,
                        opens_page,
                        is_second_sighting
                    FROM opened
                )
            SELECT
                {{values}}
            FROM {{ReconciledEvents.Identified}}
            LEFT JOIN placed USING (event_id, copy_ordinal)
            WHERE owned_day >= toDate(fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC'))
              AND owned_day < toDate(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'))
            """;
    }

    private static string Tally() =>
        $$"""
            SELECT
                day,
                toUInt64(count()) AS reports,
                sum(hashed) AS checksum
            FROM
            (
                SELECT
                    cityHash64(({{Hashed}})) AS hashed,
                    arrayJoin(arrayFilter(
                        candidate -> server_ts >= toDateTime64(candidate, 3, 'UTC') - toIntervalSecond({longest_visit_seconds:Int64} + {{Settled}})
                           AND server_ts < toDateTime64(candidate, 3, 'UTC') + toIntervalSecond(86400 + {longest_visit_seconds:Int64} + {{{IdleParameter}}:Int64} + {{Settled}}),
                        arrayMap(
                            offset -> toDate(server_ts) + offset,
                            range(
                                -intDiv(86400 + {longest_visit_seconds:Int64} + {{{IdleParameter}}:Int64} + {{Settled}}, 86400) - 1,
                                intDiv({longest_visit_seconds:Int64} + {{Settled}}, 86400) + 2)))) AS day
                FROM events
                WHERE site_id = {site_id:UUID}
                  AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64} - ({longest_visit_seconds:Int64} + {{Settled}}) * 1000, 'UTC')
                  AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + ({longest_visit_seconds:Int64} + {{{IdleParameter}}:Int64} + {{Settled}}) * 1000, 'UTC')
            )
            WHERE day >= toDate(fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC'))
              AND day < toDate(fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC'))
            GROUP BY day
            ORDER BY day
            """;
}
