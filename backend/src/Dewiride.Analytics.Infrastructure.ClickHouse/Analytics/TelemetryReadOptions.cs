namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// How many of the dashboard's questions the telemetry store is asked at once.
/// </summary>
/// <remarks>
/// The store keeps the working memory of every question it is answering at the same moment, and when
/// they no longer fit together it stops the largest. A screen opening a long range asks a dozen or more
/// questions at once, so the questions take turns (<see cref="TelemetryReadGate"/>), and these settings
/// say how many turns there are.
/// </remarks>
public sealed class TelemetryReadOptions
{
    /// <summary>Configuration section these options are bound from.</summary>
    public const string SectionName = "Dewiride:TelemetryReads";

    /// <summary>The most questions the store answers at once, for every account together.</summary>
    /// <remarks>
    /// Suited to the two gibibytes the shipped configuration gives the store, which leaves it about one
    /// gibibyte above what it holds at rest, against a quarter of one for the heaviest question a long
    /// range asks. A store given more memory can be given more turns with it, about one more for every
    /// further half gibibyte, and no more than the processor cores it runs on, since each question
    /// works on two of them.
    /// </remarks>
    public int MostAtOnce { get; init; } = 3;

    /// <summary>
    /// The most questions of one account the store answers at once, where that is to be fewer than
    /// <see cref="MostAtOnce"/>.
    /// </summary>
    /// <remarks>
    /// Left unset, one account may have every turn, which is right for an installation with one
    /// account. Set below <see cref="MostAtOnce"/> where several accounts share the store, so that
    /// somebody opening a long range on several screens leaves turns free for everybody else.
    /// </remarks>
    public int? MostAtOncePerAccount { get; init; }

    /// <summary>The most questions that wait for a turn, before the next is asked to come back.</summary>
    /// <remarks>
    /// Counted once for every account together and once for each account. A line this long is
    /// minutes of work, and a question at the back of it is better told to come back than kept.
    /// </remarks>
    public int MostWaiting { get; init; } = 256;

    /// <summary>
    /// How long a question waits for its turn before the reader is asked to come back.
    /// </summary>
    /// <remarks>
    /// Counted across every turn one question takes, retries included, and well inside the two minutes
    /// the dashboard waits for an answer to begin, so a reader is told the store is busy rather than
    /// that something went wrong. A question that has its turn runs for as long as a statement is
    /// allowed, however long it waited.
    /// </remarks>
    public TimeSpan MostWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The turns one account may have at once, after its setting is resolved.</summary>
    internal int TurnsPerAccount => MostAtOncePerAccount ?? MostAtOnce;
}
