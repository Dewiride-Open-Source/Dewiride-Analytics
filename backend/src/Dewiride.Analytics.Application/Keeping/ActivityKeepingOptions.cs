using System.ComponentModel.DataAnnotations;

namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// How the engine keeps each website's reports with whose each was and its place in its visit
/// already worked out.
/// </summary>
public sealed class ActivityKeepingOptions
{
    /// <summary>Configuration section these options are bound from.</summary>
    public const string SectionName = "Dewiride:Keeping";

    /// <summary>Whether the engine works days out and keeps them in the background, and screens read them.</summary>
    /// <remarks>
    /// Switching this off keeps nothing new, reads nothing kept and deletes nothing already kept.
    /// Nothing kept is read because nothing would then keep the kept days in step with the reports
    /// beneath them. Nothing is lost by it: every stretch is worked out from its reports, for as long
    /// as they are held, and gives the same figures.
    /// </remarks>
    public bool Enabled { get; init; } = true;

    /// <summary>How long after start-up the first run waits.</summary>
    /// <remarks>
    /// Long enough for the process to be serving requests, and a minute after the monthly totals'
    /// first run, so the two do not begin reading a year of reports at the same moment.
    /// </remarks>
    [Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan StartDelay { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>How long to wait between runs.</summary>
    /// <remarks>
    /// A day becomes ready to keep once, so a short interval costs one cheap reading of what is kept
    /// per website and run, and makes a day ready soon after its visits are over.
    /// </remarks>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How often every kept day of a website is compared with the reports held now.</summary>
    /// <remarks>
    /// Reports change after they arrive only by being corrected or removed, which is rare, so the
    /// comparison — one reading of every report of the website — is made this often rather than on
    /// every run. A day whose reports changed counts from its reports, as every day not yet kept
    /// does, until it has been worked out again.
    /// </remarks>
    [Range(typeof(TimeSpan), "00:05:00", "7.00:00:00")]
    public TimeSpan VerifyEvery { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Most days one run works out for any one website.</summary>
    /// <remarks>
    /// A website with a year of history is caught up over a few hours of runs rather than in one long
    /// one that holds up every other website. The newest go first, because they are the ones most often
    /// read.
    /// </remarks>
    [Range(1, 366)]
    public int DaysPerRun { get; init; } = 14;

    /// <summary>Most days one statement works out.</summary>
    /// <remarks>
    /// Neighbouring days are worked out together, because each needs the reports of a whole visit
    /// either side of it and those are then read once for all of them.
    /// </remarks>
    [Range(1, 31)]
    public int DaysPerStatement { get; init; } = 7;

    /// <summary>Most reports one statement reads, where more than one day would be worked out.</summary>
    /// <remarks>
    /// What one statement holds in memory grows with the reports it reads, and the default keeps it
    /// near a tenth of what the shipped store allows itself, beside the screens being read. A day that
    /// alone needs more than this is still worked out, on its own.
    /// </remarks>
    [Range(1_000, 100_000_000)]
    public long ReportsPerStatement { get; init; } = 200_000;
}
