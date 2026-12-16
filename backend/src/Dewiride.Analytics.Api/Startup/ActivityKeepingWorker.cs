using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sites;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Api.Startup;

/// <summary>
/// Keeps every website's settled days worked out in the background.
/// </summary>
/// <remarks>
/// <para>
/// A timer rather than a queue, on the terms the monthly totals are kept on: what needs working out is
/// whatever day has settled, changed or been worked out another way since the last run, and the store
/// itself is the record of that. Nothing is lost if the process stops part-way through, because a day's
/// record is written only once its rows are.
/// </para>
/// <para>
/// Every kept day of a website is compared with its reports on the website's first run in this process
/// and then once every <see cref="ActivityKeepingOptions.VerifyEvery"/>; the runs between work out only
/// the days that have no record or one written another way. A comparison counts as made only once a run
/// that made it caught up: the days it finds changed are worked out a run's worth at a time, and only a
/// comparison finds them, so until then every run compares again. When each website was last compared
/// is held here rather than stored: a process that restarts compares every website once more, which
/// costs one reading of its reports and puts nothing at risk.
/// </para>
/// <para>
/// A failure on one website does not stop the others, a run that fails as a whole does not stop the
/// loop, and a statement the client gives up on is a failure like any other rather than a reason to stop.
/// A website that fails again is passed over for a while: one run after its second failure in a row,
/// then three, then seven, and never so long that it goes untried for more than the time between
/// comparisons. Whatever made it fail may pass, and a day that is simply too large to work out costs the
/// store one attempt in that time rather than one in every run.
/// </para>
/// </remarks>
/// <param name="scopeFactory">Creates the scope each run's work is resolved from.</param>
/// <param name="options">When and how often to run.</param>
/// <param name="timeProvider">Source of the timer.</param>
/// <param name="logger">Log sink.</param>
internal sealed partial class ActivityKeepingWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ActivityKeepingOptions> options,
    TimeProvider timeProvider,
    ILogger<ActivityKeepingWorker> logger) : BackgroundService
{
    /// <summary>When each website's kept days were last compared with its reports, in this process.</summary>
    private readonly Dictionary<Guid, DateTimeOffset> compared = [];

    /// <summary>The websites whose last run failed, and how many runs pass each of them over.</summary>
    private readonly Dictionary<Guid, Setback> setbacks = [];

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        try
        {
            await Task.Delay(settings.StartDelay, timeProvider, stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(settings.Interval, timeProvider);

            do
            {
                try
                {
                    await RunAsync(settings, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception failure) when (!stoppingToken.IsCancellationRequested)
                {
                    // The stores are remote services. A run that could not even list the websites
                    // ends there, and the next one tries again: stopping here would stop the whole
                    // engine, collector included, over a database that was restarting for a moment.
                    Log.RunFailed(logger, failure);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down part-way through, whether the work was told to stop or a store went down
            // with the machine first. Every day already recorded was worked out whole, and the next
            // start works out whatever this run did not reach.
        }
    }

    private async Task RunAsync(ActivityKeepingOptions settings, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();

        await using var scope = scopeFactory.CreateAsyncScope();

        var roster = scope.ServiceProvider.GetRequiredService<ISiteRoster>();
        var keeping = scope.ServiceProvider.GetRequiredService<ActivityKeeping>();
        var sites = await roster.ListAsync(cancellationToken).ConfigureAwait(false);
        var longest = LongestSetback(settings);

        foreach (var site in sites)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (PassesOver(site.Id))
            {
                continue;
            }

            var now = timeProvider.GetUtcNow();
            var verify = !compared.TryGetValue(site.Id, out var last) || now - last >= settings.VerifyEvery;

            try
            {
                var progress = await keeping.CatchUpAsync(site, verify, cancellationToken).ConfigureAwait(false);

                Note(site.Id, progress, verify ? now : null, longest);
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                Log.SiteFailed(logger, failure, site.Id);
                SetBack(site.Id, longest);
            }
        }

        Forget(sites);

        var elapsed = timeProvider.GetElapsedTime(started);

        if (elapsed > settings.Interval)
        {
            Log.Overran(logger, sites.Count, elapsed, settings.Interval);
        }
        else
        {
            Log.Ran(logger, sites.Count, elapsed);
        }
    }

    /// <summary>
    /// The most runs a website that keeps failing is passed over: one fewer than the runs between
    /// comparisons, so it is still tried once in that time.
    /// </summary>
    private static int LongestSetback(ActivityKeepingOptions settings) =>
        Math.Max(0, (int)Math.Ceiling(settings.VerifyEvery / settings.Interval) - 1);

    /// <summary>Whether this run passes a website over, counting the run against its setback.</summary>
    private bool PassesOver(Guid siteId)
    {
        if (!setbacks.TryGetValue(siteId, out var setback) || setback.Remaining == 0)
        {
            return false;
        }

        setbacks[siteId] = setback with { Remaining = setback.Remaining - 1 };

        return true;
    }

    /// <summary>
    /// Takes in how far a run got with a website: a comparison that caught up is made again only once
    /// the time between comparisons has passed, and a website that failed is set back.
    /// </summary>
    private void Note(Guid siteId, KeepingProgress progress, DateTimeOffset? comparedAt, int longest)
    {
        if (progress == KeepingProgress.Failed)
        {
            SetBack(siteId, longest);
            return;
        }

        setbacks.Remove(siteId);

        if (progress == KeepingProgress.CaughtUp && comparedAt is { } at)
        {
            compared[siteId] = at;
        }
    }

    /// <summary>
    /// Passes a website over for the next runs: none after its first failure in a row, and twice as many
    /// and one more after each failure since, up to the longest setback.
    /// </summary>
    private void SetBack(Guid siteId, int longest)
    {
        var runs = setbacks.TryGetValue(siteId, out var previous) ? Math.Min((previous.Runs * 2) + 1, longest) : 0;

        setbacks[siteId] = new Setback(runs, runs);
    }

    /// <summary>
    /// Lets go of the websites that are no longer listed, so a process that runs for months does not
    /// hold every website it was ever asked about.
    /// </summary>
    private void Forget(IReadOnlyCollection<SiteRegistration> sites)
    {
        var listed = sites.Select(site => site.Id).ToHashSet();

        KeepOnly(compared, listed);
        KeepOnly(setbacks, listed);
    }

    private static void KeepOnly<TValue>(Dictionary<Guid, TValue> held, HashSet<Guid> listed)
    {
        foreach (var gone in held.Keys.Where(siteId => !listed.Contains(siteId)).ToArray())
        {
            held.Remove(gone);
        }
    }

    /// <summary>How long a website that failed is passed over.</summary>
    /// <param name="Runs">How many runs its latest failure passes it over for.</param>
    /// <param name="Remaining">How many of those are still to come.</param>
    private readonly record struct Setback(int Runs, int Remaining);

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 5605,
            Level = LogLevel.Debug,
            Message = "Kept the settled days of {Sites} websites worked out in {Elapsed}.")]
        public static partial void Ran(ILogger logger, int sites, TimeSpan elapsed);

        [LoggerMessage(
            EventId = 5606,
            Level = LogLevel.Information,
            Message = "Keeping each website's days worked out is switched off. Nothing already kept is "
                + "affected, and every screen counts from the reports themselves.")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(
            EventId = 5607,
            Level = LogLevel.Error,
            Message = "Keeping the days of website {SiteId} worked out failed. A later run tries again.")]
        public static partial void SiteFailed(ILogger logger, Exception failure, Guid siteId);

        [LoggerMessage(
            EventId = 5608,
            Level = LogLevel.Warning,
            Message = "Keeping the settled days of {Sites} websites worked out took {Elapsed}, longer than "
                + "the {Interval} between runs, so runs now follow one another without a pause.")]
        public static partial void Overran(ILogger logger, int sites, TimeSpan elapsed, TimeSpan interval);

        [LoggerMessage(
            EventId = 5609,
            Level = LogLevel.Error,
            Message = "Keeping each website's days worked out could not run. The next run tries again.")]
        public static partial void RunFailed(ILogger logger, Exception failure);
    }
}
