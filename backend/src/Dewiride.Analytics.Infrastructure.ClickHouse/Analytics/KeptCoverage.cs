using System.Collections.Immutable;
using System.Globalization;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Which of a website's days a screen may count from kept rows, as the store recorded them when the
/// screen asked.
/// </summary>
/// <remarks>
/// <para>
/// A day may be read from kept rows where its newest record was written by the running build — the
/// record carries the build's fingerprint, see <see cref="KeepingSqlCompiler.Fingerprint"/> — and only
/// of the generation that record names. A day before the oldest report held has nothing to read, kept or
/// not. Every other day is counted from its reports.
/// </para>
/// <para>
/// A stretch is split once: from its beginning, as far as its days can be read from kept rows, and from
/// there to its end from reports. The engine keeps days the newest first and a day is ready only once it
/// is two days old, so a stretch's unkept days are almost always its newest; anything else — the hours
/// after a release that changes how days are worked out, a day sent back by a correction to its reports —
/// passes within the hour, and meanwhile the stretch is counted from its reports from the first such day
/// on, exactly as it would be with nothing kept. One split keeps the statement one shape whatever was
/// kept, with where the split falls a bound value.
/// </para>
/// </remarks>
public sealed class KeptCoverage
{
    private readonly ImmutableDictionary<DateOnly, Guid> generations;
    private readonly DateOnly? firstReportDay;

    /// <summary>
    /// Initialises the coverage from what the store recorded.
    /// </summary>
    /// <param name="generations">
    /// The generation to read of each day whose newest record the running build wrote.
    /// </param>
    /// <param name="firstReportDay">
    /// The UTC day of the oldest report held for the website, or nothing where none is held; then no
    /// day is read from kept rows.
    /// </param>
    public KeptCoverage(IReadOnlyDictionary<DateOnly, Guid> generations, DateOnly? firstReportDay)
    {
        ArgumentNullException.ThrowIfNull(generations);

        this.generations = generations.ToImmutableDictionary();
        this.firstReportDay = firstReportDay;
    }

    /// <summary>Nothing kept: every stretch is counted from its reports.</summary>
    public static KeptCoverage Nothing { get; } = new(ImmutableDictionary<DateOnly, Guid>.Empty, null);

    /// <summary>
    /// Where a stretch's reports stop being read from kept rows, for a question that counts the reports
    /// received in it.
    /// </summary>
    /// <remarks>
    /// A report is kept under the day its visit began, which is its own day or one of the two before it
    /// (see <see cref="KeepingSqlCompiler.CompileCoverage"/>), so a day's reports are all in kept rows
    /// only where it and the two days before it are each kept or before the oldest report.
    /// </remarks>
    /// <param name="range">The stretch.</param>
    /// <returns>Where the split falls, and the generations of the days read before it.</returns>
    public KeptReading ForReports(TimeRange range) => Split(range, 2);

    /// <summary>
    /// Where a stretch's visits stop being read from kept rows, for a question that counts the visits
    /// that began in it.
    /// </summary>
    /// <remarks>
    /// A visit is kept whole under the day it began, so a day's visits are in kept rows wherever the day
    /// itself is kept or before the oldest report.
    /// </remarks>
    /// <param name="range">The stretch.</param>
    /// <returns>Where the split falls, and the generations of the days read before it.</returns>
    public KeptReading ForVisits(TimeRange range) => Split(range, 0);

    private static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    private static DateTimeOffset Midnight(DateOnly day) =>
        new(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    /// <summary>
    /// Finds the first day of a stretch whose rows, or those of the days before it a report of it can
    /// belong to, cannot be read from kept rows.
    /// </summary>
    /// <param name="range">The stretch.</param>
    /// <param name="before">How many days before a day can own one of its reports.</param>
    private KeptReading Split(TimeRange range, int before)
    {
        var first = DayOf(range.From);

        if (range.To <= range.From)
        {
            return new KeptReading(Midnight(first), []);
        }

        var last = DayOf(range.To.AddTicks(-1));
        var split = last.AddDays(1);

        for (var day = first; day <= last; day = day.AddDays(1))
        {
            if (!Enumerable.Range(0, before + 1).All(back => Holds(day.AddDays(-back))))
            {
                split = day;
                break;
            }
        }

        return new KeptReading(
            Midnight(split),
            [
                .. generations
                    .Where(kept => kept.Key >= first.AddDays(-before) && kept.Key < split)
                    .OrderBy(kept => kept.Key)
                    .Select(kept => new KeptGeneration(kept.Key, kept.Value)),
            ]);
    }

    /// <summary>Whether every row a day owns can be read from kept rows.</summary>
    private bool Holds(DateOnly day) =>
        firstReportDay is { } oldest && (day < oldest || generations.ContainsKey(day));
}

/// <summary>
/// Where a stretch stops being read from kept rows, and which generation of each day before that is read.
/// </summary>
/// <param name="KeptBefore">
/// The first instant not read from kept rows: the midnight, UTC, of the first day that cannot be. From
/// there to the end of the stretch, everything is counted from its reports.
/// </param>
/// <param name="Generations">The day and generation of every kept day read before it.</param>
public sealed record KeptReading(DateTimeOffset KeptBefore, ImmutableArray<KeptGeneration> Generations)
{
    /// <summary>Placeholder the first instant not read from kept rows binds to.</summary>
    internal const string KeptBeforeParameter = "kept_before_ms";

    /// <summary>Placeholder the days of the generations read bind to.</summary>
    internal const string KeptDaysParameter = "kept_days";

    /// <summary>Placeholder the generations read bind to.</summary>
    internal const string KeptGenerationsParameter = "kept_generations";

    /// <summary>
    /// The three values a statement reading kept rows binds: where they stop being read, and the days and
    /// generations read, as two lists of text in the same order.
    /// </summary>
    /// <returns>The values.</returns>
    public QueryParameter[] Parameters() =>
    [
        new(KeptBeforeParameter, KeptBefore.ToUnixTimeMilliseconds()),
        new(
            KeptDaysParameter,
            Generations.Select(kept => kept.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray()),
        new(
            KeptGenerationsParameter,
            Generations.Select(kept => kept.Generation.ToString("D", CultureInfo.InvariantCulture)).ToArray()),
    ];
}
