namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// How far one run got with a website's days.
/// </summary>
/// <remarks>
/// Only a run that compared every kept day with the reports held now can find a day whose reports have
/// changed since it was worked out, so a comparison that leaves days over, or fails part-way, has to be
/// made again before the days it found are worked out.
/// </remarks>
public enum KeepingProgress
{
    /// <summary>
    /// Every day that needed working out was worked out, or the website is gone and none of its days
    /// will be needed again.
    /// </summary>
    CaughtUp,

    /// <summary>
    /// The run worked out as many days as one run may, and days may be left for the next.
    /// </summary>
    Behind,

    /// <summary>
    /// At least one stretch of days failed to be worked out, and was left as it was.
    /// </summary>
    Failed,
}
