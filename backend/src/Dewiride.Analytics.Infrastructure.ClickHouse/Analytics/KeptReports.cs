using System.Collections.Frozen;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Reads a window's reports, or the visits that began in it, from the rows the engine keeps of its
/// settled days, and works out only the rest from the reports themselves.
/// </summary>
/// <remarks>
/// <para>
/// A kept row is a report with whose it was already settled and its place in its visit already found,
/// written once by <see cref="KeepingSqlCompiler"/> and read here as often as a screen asks. Where a
/// window's days are kept, a screen reads them as they are; from where its days stop being kept — the
/// <c>kept_before_ms</c> value <see cref="KeptReading"/> binds, a midnight in UTC — to its end, the reports
/// are worked out exactly as the keeper would work them out, and the two parts are put together before
/// anything is counted. Each report lands in exactly one part, so the counts above the fragment are the
/// counts of the whole window whichever part a report came from.
/// </para>
/// <para>
/// A kept row is read only under the generation of its day that the screen was told to read, so a day
/// being worked out again while a screen reads it is read whole, from one working-out or the other —
/// never both, and never neither: a replaced generation is cleared only once every screen that could
/// have been told of it has finished.
/// </para>
/// <para>
/// The statement is one shape whatever was kept: a window with nothing kept reads no kept row and works
/// everything out, and one with everything kept works nothing out — the guard on the reports read for
/// working out is false, so the store reads none of them.
/// </para>
/// <para>
/// The columns a fragment carries are fixed identifiers written by a compiler in this assembly, each a
/// column the kept rows hold.
/// </para>
/// </remarks>
internal static class KeptReports
{
    /// <summary>The selection the reports received in a window end in, with identity settled.</summary>
    public const string Received = "received";

    /// <summary>
    /// The selection the reports of the visits that began in a window end in, each with when its visit
    /// began and whether it opened a page.
    /// </summary>
    public const string Visited = "visited";

    /// <summary>Where a column of a selection's list begins, after the one before it.</summary>
    private const string ColumnIndent = ",\n            ";

    /// <summary>The first instant not read from kept rows.</summary>
    private const string KeptBefore = $"{{{KeptReading.KeptBeforeParameter}:Int64}}";

    /// <summary>
    /// Whether any of the window is left to work out from its reports: false where every day of it was
    /// kept, which leaves the store nothing to read for it.
    /// </summary>
    private const string AnythingLeft = $"{KeptBefore} < {{to_ms:Int64}}";

    /// <summary>
    /// Whether a kept row is of the generation its day is read in, matched on the day and the generation
    /// together because a working-out that kept several days at once can have one of them kept again
    /// without the others.
    /// </summary>
    private const string OfTheGenerationsRead =
        "(owned_day, generation) IN (SELECT toDate(kept.1), toUUID(kept.2) FROM (SELECT arrayJoin(arrayZip("
        + $"{{{KeptReading.KeptDaysParameter}:Array(String)}}, "
        + $"{{{KeptReading.KeptGenerationsParameter}:Array(String)}})) AS kept))";

    /// <summary>The columns the reconciliation of identity reads.</summary>
    private static readonly string[] ReadToSettleIdentity = ["surface", "visitor_key", "correlation_id", "server_ts"];

    /// <summary>The columns the grouping of reports into visits reads, besides those.</summary>
    private static readonly string[] ReadToGroupVisits = ["event_id", "kind", "path"];

    /// <summary>The columns a kept row holds.</summary>
    private static readonly FrozenSet<string> KeptColumns =
        KeepingSqlCompiler.Kept.Select(column => column.Column).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// A window's reports with the columns a count of pages and visitors reads: the selection the
    /// overview, the list of pages, the views of posts and every month counted for keeping share, so
    /// that each counts a page exactly as the others do.
    /// </summary>
    /// <remarks>
    /// Written after the columns it is checked against, since static fields are set in the order they are
    /// written.
    /// </remarks>
    public static string PageViews { get; } = Reports("kind", "surface", "path", "visitor_key", "server_ts");

    /// <summary>
    /// Writes the expressions that read the reports received in a window, with whose each was settled.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Whose a report was depends on nothing further from it than half an hour either side (see
    /// <see cref="ReconciledEvents.Reconciliation"/>), so the reports worked out are read from half an
    /// hour before the part being worked out to half an hour after the window, and only those inside both
    /// are kept: each is settled exactly as the keeper settles it, which is what lets a report counted from
    /// kept rows and one counted from its reports be counted alike.
    /// </para>
    /// <para>
    /// A report is kept under the day its visit began, which can be up to two days before the day it
    /// arrived on, so <see cref="KeptCoverage.ForReports"/> reads a day from kept rows only where the two
    /// days before it are kept too.
    /// </para>
    /// <para>
    /// Expects <c>site_id</c>, <c>from_ms</c> and <c>to_ms</c> and the values of a
    /// <see cref="KeptReading"/> to be bound.
    /// </para>
    /// </remarks>
    /// <param name="columns">The columns the reports are read with, as the kept rows name them.</param>
    /// <returns>The expressions, ending in <see cref="Received"/>.</returns>
    public static string Reports(params string[] columns)
    {
        var read = Listed(Kept(columns));
        var worked = Listed([.. columns, .. ReadToSettleIdentity.Except(columns, StringComparer.Ordinal)]);

        return $$"""
            windowed AS
                (
                    SELECT
                        {{worked}}
                    FROM events
                    WHERE site_id = {site_id:UUID}
                      AND {{AnythingLeft}}
                      AND server_ts >= fromUnixTimestamp64Milli(greatest({from_ms:Int64}, {{KeptBefore}}) - {{KeepingSqlCompiler.Settled}} * 1000, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + {{KeepingSqlCompiler.Settled}} * 1000, 'UTC')
                ),
                {{ReconciledEvents.Reconciliation}},
                {{Received}} AS
                (
                    SELECT
                        {{read}}
                    FROM {{KeepingSqlCompiler.RowsTable}}
                    WHERE site_id = {site_id:UUID}
                      AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli(least({to_ms:Int64}, {{KeptBefore}}), 'UTC')
                      AND {{OfTheGenerationsRead}}
                    UNION ALL
                    SELECT
                        {{read}}
                    FROM {{ReconciledEvents.Identified}}
                    WHERE server_ts >= fromUnixTimestamp64Milli(greatest({from_ms:Int64}, {{KeptBefore}}), 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                )
            """;
    }

    /// <summary>
    /// Writes the expressions that read the reports of every visit that began in a window, each with when
    /// its visit began and whether it opened a page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A visit is counted whole, in the window it began in, however long it ran and wherever the window
    /// ended. Its reports are found exactly as the keeper finds them: the reports worked out are read from
    /// the longest a visit can last and half an hour before the first midnight not kept — as far back as a
    /// report of a visitor key with a visit beginning after that midnight can lie, since every report under
    /// a key arrived on one day or within half an hour of it — to as far again, and an idle timeout, past the
    /// window, and grouped by <see cref="VisitGrouping"/>. A kept visit's reports are read from
    /// the window's start, before which none of them can lie, to as far past the last kept day as the
    /// keeper reads.
    /// </para>
    /// <para>
    /// A visit is kept under the day it began, so <see cref="KeptCoverage.ForVisits"/> reads a day from kept
    /// rows wherever the day itself is kept.
    /// </para>
    /// <para>
    /// Expects <c>site_id</c>, <c>from_ms</c>, <c>to_ms</c>, <c>idle_seconds</c> and
    /// <c>longest_visit_seconds</c> and the values of a <see cref="KeptReading"/> to be bound.
    /// </para>
    /// </remarks>
    /// <param name="columns">The columns the reports are read with, as the kept rows name them.</param>
    /// <returns>The expressions, ending in <see cref="Visited"/>.</returns>
    public static string Visits(params string[] columns)
    {
        var read = Listed(Kept(columns));
        var worked = Listed(
        [
            .. columns,
            .. ReadToGroupVisits.Concat(ReadToSettleIdentity).Except(columns, StringComparer.Ordinal),
        ]);

        return $$"""
            windowed AS
                (
                    SELECT
                        {{worked}}
                    FROM events
                    WHERE site_id = {site_id:UUID}
                      AND {{AnythingLeft}}
                      AND server_ts >= fromUnixTimestamp64Milli({{KeptBefore}} - ({longest_visit_seconds:Int64} + {{KeepingSqlCompiler.Settled}}) * 1000, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli({to_ms:Int64} + ({longest_visit_seconds:Int64} + {idle_seconds:Int64} + {{KeepingSqlCompiler.Settled}}) * 1000, 'UTC')
                ),
                {{ReconciledEvents.Reconciliation}},
                {{VisitGrouping.Of(VisitGrouping.EveryVisitor)}},
                {{Visited}} AS
                (
                    SELECT
                        {{read}},
                        assumeNotNull(visit_started_at) AS visit_started_at,
                        opens_page
                    FROM {{KeepingSqlCompiler.RowsTable}}
                    WHERE site_id = {site_id:UUID}
                      AND server_ts >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND server_ts < fromUnixTimestamp64Milli(least({to_ms:Int64}, {{KeptBefore}}) + ({longest_visit_seconds:Int64} + {idle_seconds:Int64} + {{KeepingSqlCompiler.Settled}}) * 1000, 'UTC')
                      AND visit_started_at >= fromUnixTimestamp64Milli({from_ms:Int64}, 'UTC')
                      AND visit_started_at < fromUnixTimestamp64Milli(least({to_ms:Int64}, {{KeptBefore}}), 'UTC')
                      AND {{OfTheGenerationsRead}}
                    UNION ALL
                    SELECT
                        {{read}},
                        visit_started_at,
                        opens_page
                    FROM
                    (
                        SELECT
                            *,
                            min(server_ts) OVER (PARTITION BY visitor_key, visit_ordinal) AS visit_started_at
                        FROM opened
                    )
                    WHERE visit_started_at >= fromUnixTimestamp64Milli(greatest({from_ms:Int64}, {{KeptBefore}}), 'UTC')
                      AND visit_started_at < fromUnixTimestamp64Milli({to_ms:Int64}, 'UTC')
                )
            """;
    }

    /// <summary>Lists columns for a selection.</summary>
    /// <param name="columns">The columns.</param>
    /// <returns>The list, ready to place at the column a selection's list begins at.</returns>
    private static string Listed(IEnumerable<string> columns) => string.Join(ColumnIndent, columns);

    /// <summary>Checks that every column is one the kept rows hold.</summary>
    /// <param name="columns">The columns.</param>
    /// <returns>The same columns.</returns>
    /// <exception cref="ArgumentException">A column is not one the kept rows hold.</exception>
    private static string[] Kept(string[] columns)
    {
        var unknown = columns.FirstOrDefault(column => !KeptColumns.Contains(column));

        return unknown is null
            ? columns
            : throw new ArgumentException($"The kept rows hold no column {unknown}.", nameof(columns));
    }
}
