using System.Collections.Immutable;

namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// Works out a website's reports a UTC day at a time — whose each was, once the two halves of the
/// measurement are reconciled, and which visit it belongs to — and keeps the answer.
/// </summary>
/// <remarks>
/// <para>
/// For the parts of the product that work on behalf of the system rather than on behalf of a person,
/// on the same terms as <see cref="Consolidation.IMonthConsolidation"/>: the website comes from the
/// control plane rather than from a request, so there is no caller whose membership could be checked
/// and no <see cref="Tenancy.TenantScope"/> to take. Nothing reachable from a request may use this.
/// </para>
/// <para>
/// A report is kept under the UTC day its visit began, or under its own UTC day where it belongs to no
/// visit, so a visit is kept whole under one day. A day is worked out from the reports of a whole visit
/// either side of it, which is everything that decides any visit beginning on it; working it out again
/// therefore gives the same rows, and a day is ready to keep once that stretch is over.
/// </para>
/// <para>
/// Each working-out is written under a generation of its own and recorded against every day it kept,
/// with a fingerprint of how it was worked out and a tally of the reports it was worked out from. A
/// reader takes a day only from the generation its newest record names, and only while that record's
/// fingerprint is the one this build would write.
/// </para>
/// </remarks>
public interface IActivityKeeper
{
    /// <summary>
    /// The fingerprint of how this build works a day out, for the idle timeout it is given.
    /// </summary>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <returns>The fingerprint.</returns>
    string FingerprintFor(TimeSpan idleTimeout);

    /// <summary>
    /// Reads the UTC day of the oldest report held for a website.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The day, or nothing where no report is held.</returns>
    Task<DateOnly?> FirstReportDayAsync(Guid siteId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the newest record of every day kept for a website.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One record per day, oldest first.</returns>
    Task<ImmutableArray<KeptDay>> ReadKeptAsync(Guid siteId, CancellationToken cancellationToken);

    /// <summary>
    /// Tallies, for each UTC day of a stretch, the reports held now that a working-out of that day
    /// reads.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One tally per day whose working-out reads any report, oldest first; the others read none.</returns>
    Task<ImmutableArray<SurveyedDay>> SurveyAsync(
        Guid siteId,
        DateOnly first,
        DateOnly last,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken);

    /// <summary>
    /// Works out a stretch of days and keeps them, as a new generation recorded against each.
    /// </summary>
    /// <param name="stretch">The days, and the tallies they are recorded with.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once the days are kept and recorded.</returns>
    Task KeepAsync(DayStretch stretch, CancellationToken cancellationToken);

    /// <summary>
    /// Lists every generation a website's kept rows were written under, by the day they are kept under.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Each day and generation holding rows, oldest day first.</returns>
    Task<ImmutableArray<KeptGeneration>> ListGenerationsAsync(Guid siteId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the rows of generations no reader will take again.
    /// </summary>
    /// <param name="siteId">The website.</param>
    /// <param name="generations">The days and generations whose rows go.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once the rows no longer answer.</returns>
    Task ClearAsync(Guid siteId, ImmutableArray<KeptGeneration> generations, CancellationToken cancellationToken);
}

/// <summary>
/// How many reports a working-out read, and the sum of their hashes.
/// </summary>
/// <remarks>
/// Compared with the same tally of the reports held later, which differs once any report it read was
/// corrected or removed. The hashes are added modulo 2^64, so the order the reports are read in makes
/// no difference.
/// </remarks>
/// <param name="Reports">How many reports.</param>
/// <param name="Checksum">The sum of their hashes.</param>
public readonly record struct DayTally(ulong Reports, ulong Checksum);

/// <summary>
/// One day's tally of the reports its working-out reads.
/// </summary>
/// <param name="Day">The UTC day.</param>
/// <param name="Tally">The tally.</param>
public sealed record SurveyedDay(DateOnly Day, DayTally Tally);

/// <summary>
/// The newest record of one kept day.
/// </summary>
/// <param name="Day">The UTC day.</param>
/// <param name="Generation">The generation whose rows a reader takes for it.</param>
/// <param name="Fingerprint">How it was worked out.</param>
/// <param name="Tally">The reports it was worked out from.</param>
/// <param name="KeptAt">When the record was written.</param>
public sealed record KeptDay(DateOnly Day, Guid Generation, string Fingerprint, DayTally Tally, DateTimeOffset KeptAt);

/// <summary>
/// A day and a generation some kept rows were written under.
/// </summary>
/// <param name="Day">The UTC day the rows are kept under.</param>
/// <param name="Generation">The generation that wrote them.</param>
public sealed record KeptGeneration(DateOnly Day, Guid Generation);

/// <summary>
/// Consecutive days to work out in one statement.
/// </summary>
/// <param name="SiteId">The website.</param>
/// <param name="First">The first day.</param>
/// <param name="Last">The last day.</param>
/// <param name="IdleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
/// <param name="Tallies">
/// Each day's tally of the reports its working-out reads, as surveyed before the statement runs; a day
/// with none is absent.
/// </param>
public sealed record DayStretch(
    Guid SiteId,
    DateOnly First,
    DateOnly Last,
    TimeSpan IdleTimeout,
    ImmutableDictionary<DateOnly, DayTally> Tallies);
