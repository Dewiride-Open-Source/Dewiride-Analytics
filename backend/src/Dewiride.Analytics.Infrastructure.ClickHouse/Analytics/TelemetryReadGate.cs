using System.Threading.RateLimiting;
using ClickHouse.Driver;
using Dewiride.Analytics.Application.Analytics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Gives the dashboard's questions their turns at the telemetry store.
/// </summary>
/// <remarks>
/// <para>
/// The store answers every question it is asked at the same moment, each holding its working memory
/// until it finishes, and when the questions in flight no longer fit together it stops the largest. A
/// screen opening a long range asks a dozen or more at once, so here a question waits for a turn
/// instead: at most <see cref="TelemetryReadOptions.MostAtOnce"/> are with the store together, and at
/// most <see cref="TelemetryReadOptions.MostAtOncePerAccount"/> of them for one account. The account's
/// turn is taken before the store's, so one account's surplus waits behind its own questions rather
/// than in front of everybody else's, and each turn is handed on oldest first.
/// </para>
/// <para>
/// A question the store turns away for want of room is put to it again a moment later, up to
/// <see cref="MostAttempts"/> times in all, and every turn it holds is given back before it pauses. The
/// pauses are fixed rather than scattered, because the turns already keep retries from reaching the
/// store together. A question the store keeps turning away, one still without a turn
/// <see cref="TelemetryReadOptions.MostWait"/> after it was asked, and one arriving at a full line all
/// end in <see cref="TelemetryStoreBusyException"/>, which tells the reader to come back rather than
/// that something went wrong. A reader who leaves gives up their place without having used a turn.
/// </para>
/// <para>
/// The engine's own background work — judging visits, keeping months, reading sitemaps — does not
/// queue here. Each asks one question at a time, tries again on its next round, and has the room the
/// turns leave in the store's memory.
/// </para>
/// </remarks>
internal sealed partial class TelemetryReadGate : IDisposable
{
    /// <summary>How many times a question is put to the store before the reader is asked to come back.</summary>
    internal const int MostAttempts = 3;

    /// <summary>The store's code for a question stopped because memory ran out.</summary>
    private const int MemoryLimitExceeded = 241;

    /// <summary>The store's code for being asked more questions at once than it allows.</summary>
    private const int TooManySimultaneousQueries = 202;

    /// <summary>The store's code for judging itself too loaded to start another question.</summary>
    private const int ServerOverloaded = 745;

    /// <summary>
    /// How the store names the memory of every question together, as against one question's own
    /// allowance or one user's, which no pause would change.
    /// </summary>
    private const string WholeStore = "(total)";

    /// <summary>The pause after each refusal but the last, in the order they come.</summary>
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500)];

    private readonly ConcurrencyLimiter _store;
    private readonly PartitionedRateLimiter<Guid> _accounts;
    private readonly int _mostWaiting;
    private readonly TimeSpan _mostWait;
    private readonly TimeProvider _time;
    private readonly ILogger<TelemetryReadGate> _logger;

    /// <summary>Creates the turns.</summary>
    /// <param name="options">How many turns there are.</param>
    /// <param name="time">The clock a question's wait and its pauses are measured by.</param>
    /// <param name="logger">Where a refusal is recorded.</param>
    public TelemetryReadGate(
        IOptions<TelemetryReadOptions> options,
        TimeProvider time,
        ILogger<TelemetryReadGate> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        var settings = options.Value;
        var perAccount = Turns(settings.TurnsPerAccount, settings.MostWaiting);

        _store = new ConcurrencyLimiter(Turns(settings.MostAtOnce, settings.MostWaiting));
        _accounts = PartitionedRateLimiter.Create<Guid, Guid>(
            account => RateLimitPartition.GetConcurrencyLimiter(account, _ => perAccount));
        _mostWaiting = settings.MostWaiting;
        _mostWait = settings.MostWait;
        _time = time;
        _logger = logger;
    }

    /// <summary>Why the store turned a question away.</summary>
    internal enum Refusal
    {
        /// <summary>The questions it was answering held all the memory it allows itself.</summary>
        MemorySpokenFor,

        /// <summary>It was answering as many questions as it allows.</summary>
        TooManyQuestions,

        /// <summary>It judged itself too loaded to start another.</summary>
        Overloaded,

        /// <summary>It could not be reached, as while it restarts.</summary>
        Unreachable,
    }

    /// <summary>
    /// Puts a question to the store on its turn, and reads the whole answer while the turn is held.
    /// </summary>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="account">The account the question is asked for.</param>
    /// <param name="question">What is being asked, for the log; never anything the question is about.</param>
    /// <param name="read">Asks the question and reads its answer to the end.</param>
    /// <param name="cancellationToken">Cancelled when the reader leaves.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="TelemetryStoreBusyException">The store had no room for the question.</exception>
    public async Task<T> ReadAsync<T>(
        Guid account,
        string question,
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);

        using var patience = new CancellationTokenSource(_mostWait, _time);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, patience.Token);

        for (var attempt = 1; attempt < MostAttempts; attempt++)
        {
            try
            {
                return await AttemptAsync(account, question, read, waiting.Token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception refused) when (RefusalOf(refused) is { } refusal && !cancellationToken.IsCancellationRequested)
            {
                Log.TurnedAway(_logger, question, refusal, attempt, Pauses[attempt - 1]);
            }

            await Task.Delay(Pauses[attempt - 1], _time, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await AttemptAsync(account, question, read, waiting.Token, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception refused) when (RefusalOf(refused) is { } refusal && !cancellationToken.IsCancellationRequested)
        {
            Log.StayedBusy(_logger, question, refusal, MostAttempts);

            throw new TelemetryStoreBusyException(
                $"The telemetry store turned {question} away {MostAttempts} times, the last for {refusal}.",
                refused);
        }
    }

    /// <summary>
    /// Reads why the store turned a question away, where a pause could change its answer.
    /// </summary>
    /// <remarks>
    /// Memory is a refusal of this kind only where it was the store's memory as a whole that ran out.
    /// A question that outgrows its own allowance outgrows it however often it is asked, and is a fault
    /// to be seen rather than a wait to be hidden. A statement that runs out of the time it is allowed
    /// is the same, and arrives as a cancellation rather than as anything read here.
    /// </remarks>
    /// <param name="exception">What asking the question threw.</param>
    /// <returns>Why it was turned away, or <see langword="null"/> where it was not turned away for room.</returns>
    internal static Refusal? RefusalOf(Exception exception) =>
        exception switch
        {
            ClickHouseServerException { ErrorCode: MemoryLimitExceeded } memory
                when memory.Message.Contains(WholeStore, StringComparison.Ordinal) => Refusal.MemorySpokenFor,
            ClickHouseServerException { ErrorCode: TooManySimultaneousQueries } => Refusal.TooManyQuestions,
            ClickHouseServerException { ErrorCode: ServerOverloaded } => Refusal.Overloaded,
            HttpRequestException => Refusal.Unreachable,
            _ => null,
        };

    /// <summary>Gives back every turn and turns away everybody still waiting.</summary>
    public void Dispose()
    {
        _accounts.Dispose();
        _store.Dispose();
    }

    /// <summary>
    /// Takes the account's turn and then the store's, and reads the answer while holding both.
    /// </summary>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="account">The account the question is asked for.</param>
    /// <param name="question">What is being asked, for the log.</param>
    /// <param name="read">Asks the question and reads its answer to the end.</param>
    /// <param name="waiting">Cancelled when the reader leaves, or when the question has waited its longest.</param>
    /// <param name="cancellationToken">Cancelled when the reader leaves.</param>
    /// <returns>The answer.</returns>
    private async Task<T> AttemptAsync<T>(
        Guid account,
        string question,
        Func<CancellationToken, Task<T>> read,
        CancellationToken waiting,
        CancellationToken cancellationToken)
    {
        using var accountTurn = await TurnAsync(_accounts.AcquireAsync(account, 1, waiting), question, cancellationToken)
            .ConfigureAwait(false);
        using var storeTurn = await TurnAsync(_store.AcquireAsync(1, waiting), question, cancellationToken)
            .ConfigureAwait(false);

        return await read(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for one turn, and turns a wait that went on too long, or a line that was full, into the
    /// store being busy.
    /// </summary>
    /// <param name="asking">The turn, asked for.</param>
    /// <param name="question">What is being asked, for the log.</param>
    /// <param name="cancellationToken">Cancelled when the reader leaves, which is not the store being busy.</param>
    /// <returns>The turn, which the caller gives back.</returns>
    private async Task<RateLimitLease> TurnAsync(
        ValueTask<RateLimitLease> asking,
        string question,
        CancellationToken cancellationToken)
    {
        RateLimitLease turn;

        try
        {
            turn = await asking.ConfigureAwait(false);
        }
        catch (OperationCanceledException waited) when (!cancellationToken.IsCancellationRequested)
        {
            Log.WaitedTooLong(_logger, question, _mostWait);

            throw new TelemetryStoreBusyException(
                $"{question} was still waiting for a turn at the telemetry store {_mostWait} after it was asked.",
                waited);
        }

        if (turn.IsAcquired)
        {
            return turn;
        }

        turn.Dispose();
        Log.LineFull(_logger, question, _mostWaiting);

        throw new TelemetryStoreBusyException(
            $"{question} found {_mostWaiting} questions already waiting for the telemetry store.");
    }

    private static ConcurrencyLimiterOptions Turns(int atOnce, int waiting) =>
        new()
        {
            PermitLimit = atOnce,
            QueueLimit = waiting,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        };

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 2101,
            Level = LogLevel.Warning,
            Message = "The telemetry store turned {Question} away for {Refusal} on attempt {Attempt}; asking again in {Pause}.")]
        public static partial void TurnedAway(
            ILogger logger,
            string question,
            Refusal refusal,
            int attempt,
            TimeSpan pause);

        [LoggerMessage(
            EventId = 2102,
            Level = LogLevel.Warning,
            Message = "The telemetry store turned {Question} away {Attempts} times, the last for {Refusal}; the reader is asked to come back.")]
        public static partial void StayedBusy(ILogger logger, string question, Refusal refusal, int attempts);

        [LoggerMessage(
            EventId = 2103,
            Level = LogLevel.Warning,
            Message = "{Question} was still waiting for a turn at the telemetry store {MostWait} after it was asked; the reader is asked to come back.")]
        public static partial void WaitedTooLong(ILogger logger, string question, TimeSpan mostWait);

        [LoggerMessage(
            EventId = 2104,
            Level = LogLevel.Warning,
            Message = "{Question} found {MostWaiting} questions already waiting for the telemetry store; the reader is asked to come back.")]
        public static partial void LineFull(ILogger logger, string question, int mostWaiting);
    }
}
