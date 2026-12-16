using System.Collections.Immutable;
using Dewiride.Analytics.Application.Telemetry;

namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// Decides which of a website's days to work out on this run, and how to share them between statements.
/// </summary>
/// <remarks>
/// <para>
/// A day is worked out from the reports of a whole visit either side of it — from
/// <see cref="VisitorKeys.LongestVisit"/> and <see cref="EchoedDeliveries.Settled"/> before its first
/// instant to those and an idle timeout after its last — which is everything that decides whose any of
/// its reports were and which visit they belong to. The half hour is there because a key's reports can
/// run that far past either end of its own day, where a report from a website's own server is given to
/// the browser that answered it, and because whose a report was rests on what arrived that long either
/// side of it. A day is ready once that stretch is over and every report in it has reached the store,
/// and it stays workable for as long as every one of those reports is held.
/// </para>
/// <para>
/// Within that, a day is worked out when nothing is kept of it, when what is kept was worked out by
/// other statements or with another idle timeout, or — where the reports held now have been tallied —
/// when the reports its working-out reads are no longer the ones it was worked out from. The newest go
/// first, because they are the ones read most often. A day without a single report is kept too, holding
/// nothing, so a reader never has to work out a quiet day from its reports to learn that it was quiet.
/// </para>
/// </remarks>
public static class DaysToKeep
{
    /// <summary>
    /// How long a day waits after the last instant its working-out reads, for reports still on their way
    /// into the store.
    /// </summary>
    internal static readonly TimeSpan Margin = TimeSpan.FromMinutes(10);

    /// <summary>The first instant a working-out of a day reads.</summary>
    /// <param name="day">The UTC day.</param>
    /// <returns>The instant.</returns>
    public static DateTimeOffset ReadsFrom(DateOnly day) =>
        Midnight(day) - VisitorKeys.LongestVisit - EchoedDeliveries.Settled;

    /// <summary>The instant after the last a working-out of a day reads.</summary>
    /// <param name="day">The UTC day.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <returns>The instant.</returns>
    public static DateTimeOffset ReadsTo(DateOnly day, TimeSpan idleTimeout) =>
        Midnight(day.AddDays(1)) + VisitorKeys.LongestVisit + idleTimeout + EchoedDeliveries.Settled;

    /// <summary>The newest UTC day whose working-out reads nothing still to come.</summary>
    /// <param name="now">The present moment.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <returns>The day.</returns>
    public static DateOnly LastSettled(DateTimeOffset now, TimeSpan idleTimeout)
    {
        var readUpTo = now - VisitorKeys.LongestVisit - idleTimeout - EchoedDeliveries.Settled - Margin;

        return DateOnly.FromDateTime(readUpTo.UtcDateTime).AddDays(-1);
    }

    /// <summary>Whether every report a working-out of a day reads is still held.</summary>
    /// <param name="day">The UTC day.</param>
    /// <param name="now">The present moment.</param>
    /// <returns><see langword="true"/> where the day may be worked out.</returns>
    public static bool Countable(DateOnly day, DateTimeOffset now) =>
        now < Retention.CountableUntil(Midnight(day) - EchoedDeliveries.Settled);

    /// <summary>
    /// Chooses the days to work out, the newest first.
    /// </summary>
    /// <param name="firstReportDay">The UTC day of the oldest report held for the website.</param>
    /// <param name="kept">The newest record of each day kept for it.</param>
    /// <param name="fingerprint">How this build works a day out.</param>
    /// <param name="held">
    /// Each day's tally of the reports held now that its working-out reads, where those were tallied on
    /// this run; nothing where they were not, and then a kept day's reports are taken as unchanged.
    /// </param>
    /// <param name="now">The present moment.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="most">The most days to choose.</param>
    /// <returns>The days, newest first.</returns>
    public static ImmutableArray<DateOnly> Choose(
        DateOnly firstReportDay,
        IReadOnlyDictionary<DateOnly, KeptDay> kept,
        string fingerprint,
        IReadOnlyDictionary<DateOnly, DayTally>? held,
        DateTimeOffset now,
        TimeSpan idleTimeout,
        int most)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 1);

        var chosen = ImmutableArray.CreateBuilder<DateOnly>();

        for (var day = LastSettled(now, idleTimeout);
             day >= firstReportDay && chosen.Count < most && Countable(day, now);
             day = day.AddDays(-1))
        {
            if (NeedsWork(kept.GetValueOrDefault(day), fingerprint, held?.GetValueOrDefault(day)))
            {
                chosen.Add(day);
            }
        }

        return chosen.DrainToImmutable();
    }

    /// <summary>
    /// Shares chosen days between statements: neighbouring days together, up to a number of days and of
    /// reports read.
    /// </summary>
    /// <remarks>
    /// The reports a statement reads are counted as the sum of what each of its days' working-outs reads,
    /// which is at least what the statement reads, since every report it reads is read by one of them.
    /// A day that alone reads more is still worked out, on its own.
    /// </remarks>
    /// <param name="chosen">The days, newest first.</param>
    /// <param name="tallies">Each day's tally of the reports its working-out reads; a day with none is absent.</param>
    /// <param name="mostDays">The most days one statement works out.</param>
    /// <param name="mostReports">The most reports one statement reads, where it works out more than one day.</param>
    /// <returns>The first and last day of each statement's stretch, newest stretch first.</returns>
    public static ImmutableArray<(DateOnly First, DateOnly Last)> Stretches(
        ImmutableArray<DateOnly> chosen,
        IReadOnlyDictionary<DateOnly, DayTally> tallies,
        int mostDays,
        long mostReports)
    {
        ArgumentNullException.ThrowIfNull(tallies);
        ArgumentOutOfRangeException.ThrowIfLessThan(mostDays, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(mostReports, 1);

        var stretches = ImmutableArray.CreateBuilder<(DateOnly First, DateOnly Last)>();
        var budget = (ulong)mostReports;
        var at = 0;

        while (at < chosen.Length)
        {
            var last = chosen[at];
            var first = last;
            var reports = Reports(tallies, last);
            var next = at + 1;

            while (next < chosen.Length
                   && chosen[next] == first.AddDays(-1)
                   && next - at < mostDays
                   && reports + Reports(tallies, chosen[next]) <= budget)
            {
                first = chosen[next];
                reports += Reports(tallies, first);
                next++;
            }

            stretches.Add((first, last));
            at = next;
        }

        return stretches.DrainToImmutable();
    }

    private static bool NeedsWork(KeptDay? record, string fingerprint, DayTally? held) =>
        record is null
        || !string.Equals(record.Fingerprint, fingerprint, StringComparison.Ordinal)
        || (held is { } tally && tally != record.Tally);

    private static ulong Reports(IReadOnlyDictionary<DateOnly, DayTally> tallies, DateOnly day) =>
        tallies.GetValueOrDefault(day).Reports;

    private static DateTimeOffset Midnight(DateOnly day) =>
        new(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
}
