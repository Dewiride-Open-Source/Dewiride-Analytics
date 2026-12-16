using System.Collections.Immutable;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// Keeps a website's days worked out, a few per run, and clears away what nobody will read again.
/// </summary>
/// <remarks>
/// <para>
/// It only adds, and deletes only rows it wrote that a newer working-out has replaced. A website's kept
/// days go when the website does, by the same removal that takes its reports.
/// </para>
/// <para>
/// A stretch of days that fails to be worked out is left as it was and tried again on a later run; the
/// stretches after it are worked out regardless. Each stretch is begun only while nothing can remove the
/// website, so a website removed in the meantime has no more of its days worked out. A statement already
/// running in the store when this process stops runs on to its end without it, and what it writes for a
/// website removed in those seconds belongs to a website no screen can ask about any more, and is deleted
/// with time as the reports it was worked out from are.
/// </para>
/// <para>
/// The reports a stretch is worked out from are tallied before the statement that works it out runs,
/// never after. A report corrected in between then leaves the day recorded with a tally that no longer
/// matches the reports held, which works the day out again the next time they are compared; tallied
/// afterwards, the correction would be recorded as already included, and the day would never be worked
/// out again.
/// </para>
/// </remarks>
/// <param name="roster">Which websites still exist.</param>
/// <param name="keeper">Where days are worked out and kept.</param>
/// <param name="options">How many days a run works out.</param>
/// <param name="classification">How long a visit may be quiet before it counts as over.</param>
/// <param name="clock">The present moment.</param>
/// <param name="logger">Log sink.</param>
public sealed partial class ActivityKeeping(
    ISiteRoster roster,
    IActivityKeeper keeper,
    IOptions<ActivityKeepingOptions> options,
    IOptions<ClassificationOptions> classification,
    TimeProvider clock,
    ILogger<ActivityKeeping> logger)
{
    /// <summary>
    /// Works out and keeps whichever of a website's days need it.
    /// </summary>
    /// <param name="site">The website.</param>
    /// <param name="verify">
    /// Whether to compare every kept day with the reports held now, and clear away rows nobody will read
    /// again.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>How far the run got.</returns>
    public async Task<KeepingProgress> CatchUpAsync(SiteRegistration site, bool verify, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var idleTimeout = classification.Value.IdleTimeout;
        var now = clock.GetUtcNow();
        var last = DaysToKeep.LastSettled(now, idleTimeout);

        if (await keeper.FirstReportDayAsync(site.Id, cancellationToken).ConfigureAwait(false) is not { } first
            || first > last)
        {
            return KeepingProgress.CaughtUp;
        }

        var kept = (await keeper.ReadKeptAsync(site.Id, cancellationToken).ConfigureAwait(false))
            .ToImmutableDictionary(day => day.Day);
        var held = verify
            ? await TallyAsync(site.Id, first, last, idleTimeout, cancellationToken).ConfigureAwait(false)
            : null;
        var chosen = DaysToKeep.Choose(
            first,
            kept,
            keeper.FingerprintFor(idleTimeout),
            held,
            now,
            idleTimeout,
            settings.DaysPerRun);

        var progress = KeepingProgress.CaughtUp;

        if (!chosen.IsEmpty)
        {
            var tallies = held
                ?? await TallyAsync(site.Id, chosen[^1], chosen[0], idleTimeout, cancellationToken).ConfigureAwait(false);

            progress = await KeepAsync(site, chosen, tallies, idleTimeout, cancellationToken).ConfigureAwait(false);
        }

        if (verify)
        {
            await ClearAsync(site.Id, cancellationToken).ConfigureAwait(false);
        }

        return progress;
    }

    private async Task<ImmutableDictionary<DateOnly, DayTally>> TallyAsync(
        Guid siteId,
        DateOnly first,
        DateOnly last,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken)
    {
        var surveyed = await keeper.SurveyAsync(siteId, first, last, idleTimeout, cancellationToken)
            .ConfigureAwait(false);

        return surveyed.ToImmutableDictionary(day => day.Day, day => day.Tally);
    }

    private async Task<KeepingProgress> KeepAsync(
        SiteRegistration site,
        ImmutableArray<DateOnly> chosen,
        ImmutableDictionary<DateOnly, DayTally> tallies,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var kept = 0;
        var failed = false;

        foreach (var (first, last) in DaysToKeep.Stretches(chosen, tallies, settings.DaysPerStatement, settings.ReportsPerStatement))
        {
            var stretch = new DayStretch(
                site.Id,
                first,
                last,
                idleTimeout,
                tallies.Where(day => day.Key >= first && day.Key <= last).ToImmutableDictionary());

            try
            {
                if (!await roster
                        .WhileItExistsAsync(site.Id, token => keeper.KeepAsync(stretch, token), cancellationToken)
                        .ConfigureAwait(false))
                {
                    return KeepingProgress.CaughtUp;
                }

                kept += last.DayNumber - first.DayNumber + 1;
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                Log.StretchFailed(logger, failure, site.Id, first, last);
                failed = true;
            }
        }

        Log.Kept(logger, kept, site.Id);

        if (failed)
        {
            return KeepingProgress.Failed;
        }

        return chosen.Length < settings.DaysPerRun ? KeepingProgress.CaughtUp : KeepingProgress.Behind;
    }

    private async Task ClearAsync(Guid siteId, CancellationToken cancellationToken)
    {
        try
        {
            var kept = (await keeper.ReadKeptAsync(siteId, cancellationToken).ConfigureAwait(false))
                .ToImmutableDictionary(day => day.Day);
            var present = await keeper.ListGenerationsAsync(siteId, cancellationToken).ConfigureAwait(false);
            var cleared = GenerationsToClear.Choose(kept, present, clock.GetUtcNow());

            if (!cleared.IsEmpty)
            {
                await keeper.ClearAsync(siteId, cleared, cancellationToken).ConfigureAwait(false);
                Log.Cleared(logger, cleared.Length, siteId);
            }
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            Log.ClearFailed(logger, failure, siteId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 5601,
            Level = LogLevel.Debug,
            Message = "Kept {Days} worked-out days of website {SiteId}.")]
        public static partial void Kept(ILogger logger, int days, Guid siteId);

        [LoggerMessage(
            EventId = 5602,
            Level = LogLevel.Error,
            Message = "Working out the days {First} to {Last} of website {SiteId} failed. They are read from "
                + "their reports until a later run works them out.")]
        public static partial void StretchFailed(ILogger logger, Exception failure, Guid siteId, DateOnly first, DateOnly last);

        [LoggerMessage(
            EventId = 5603,
            Level = LogLevel.Debug,
            Message = "Cleared {Generations} replaced working-outs of days of website {SiteId}.")]
        public static partial void Cleared(ILogger logger, int generations, Guid siteId);

        [LoggerMessage(
            EventId = 5604,
            Level = LogLevel.Warning,
            Message = "Clearing the replaced working-outs of website {SiteId} failed. Nothing reads them, and "
                + "the next comparison tries again.")]
        public static partial void ClearFailed(ILogger logger, Exception failure, Guid siteId);
    }
}
