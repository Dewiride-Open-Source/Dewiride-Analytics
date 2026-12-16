namespace Dewiride.Analytics.Application.Analytics;

/// <summary>
/// The telemetry store could not take a question on now, and is expected to shortly.
/// </summary>
/// <remarks>
/// <para>
/// Thrown in place of a failure when nothing about the question was wrong and the store simply had no
/// room for it: its memory was spoken for by the questions it was already answering, it was answering
/// as many as it allows, it could not be reached for the moment, or the question could not get a turn
/// within the time a reader can reasonably be kept waiting.
/// </para>
/// <para>
/// Asking again a few seconds later is the answer, so the web surface tells the reader to rather than
/// reporting a fault. The message names the question that was turned away and why, for the log; it
/// never carries anything the question was about.
/// </para>
/// </remarks>
public sealed class TelemetryStoreBusyException : Exception
{
    /// <summary>Creates the exception with a general description.</summary>
    public TelemetryStoreBusyException()
        : base("The telemetry store was too busy to answer.")
    {
    }

    /// <summary>Creates the exception with the given description.</summary>
    /// <param name="message">What was turned away, and why.</param>
    public TelemetryStoreBusyException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the given description and the refusal behind it.</summary>
    /// <param name="message">What was turned away, and why.</param>
    /// <param name="innerException">The store's own refusal.</param>
    public TelemetryStoreBusyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
