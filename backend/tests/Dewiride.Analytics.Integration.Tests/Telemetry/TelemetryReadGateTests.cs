using System.Threading.Channels;
using ClickHouse.Driver;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Dewiride.Analytics.Integration.Tests.Telemetry;

/// <summary>
/// Covers how the dashboard's questions take their turns at the telemetry store.
/// </summary>
/// <remarks>
/// No store is involved: every question is held open, answered or refused by the test, which is how a
/// question with the store is told from one still waiting for its turn. A turn handed on is taken on
/// another thread an instant later, so these tests wait in real time for a question to have been asked,
/// and only ever for something that has to happen.
/// </remarks>
public sealed class TelemetryReadGateTests
{
    private const string Question = "GetOverviewAsync";
    private const int EventualAnswer = 42;

    /// <summary>What the store says when one question outgrows the memory it is allowed on its own.</summary>
    private const string OwnAllowanceSpent =
        "Code: 241. DB::Exception: Query memory limit exceeded: would use 1.00 GiB (attempt to allocate chunk of 4.16 MiB), "
        + "maximum: 1.00 GiB. (MEMORY_LIMIT_EXCEEDED)";

    private static readonly TimeSpan RealTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FirstPause = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SecondPause = TimeSpan.FromMilliseconds(1500);

    private readonly WatchedClock _clock = new();
    private readonly FakeLogger<TelemetryReadGate> _log = new();

    [Fact]
    public async Task No_More_Questions_Than_The_Store_Has_Turns_For_Are_With_It_At_Once()
    {
        using var gate = Gate(mostAtOnce: 2);
        HeldQuestion[] questions = [new(), new(), new()];

        var answers = questions.Select(question => Ask(gate, Guid.NewGuid(), question.ReadAsync)).ToArray();

        await questions[0].AskedAsync();
        await questions[1].AskedAsync();
        questions[2].WasAsked.Should().BeFalse();

        questions[0].Answer(1);
        await questions[2].AskedAsync();

        questions[1].Answer(2);
        questions[2].Answer(3);

        (await Task.WhenAll(answers).WaitAsync(RealTime, Cancellation.Token)).Should().Equal(1, 2, 3);
    }

    /// <summary>
    /// An account takes its own turn before the store's, so the questions it asks beyond its share wait
    /// without holding any of the store's turns, and another account's question is asked at once.
    /// </summary>
    [Fact]
    public async Task One_Account_Has_No_More_Than_Its_Own_Turns_And_Keeps_Nobody_Else_Waiting()
    {
        using var gate = Gate(mostAtOnce: 2, mostAtOncePerAccount: 1);
        var busyAccount = Guid.NewGuid();
        HeldQuestion[] busy = [new(), new(), new()];
        var another = new HeldQuestion();

        Task<int>[] answers =
        [
            .. busy.Select(question => Ask(gate, busyAccount, question.ReadAsync)),
            Ask(gate, Guid.NewGuid(), another.ReadAsync),
        ];

        await busy[0].AskedAsync();
        await another.AskedAsync();
        busy[1].WasAsked.Should().BeFalse();
        busy[2].WasAsked.Should().BeFalse();

        busy[0].Answer(1);
        await busy[1].AskedAsync();
        busy[2].WasAsked.Should().BeFalse();

        busy[1].Answer(2);
        await busy[2].AskedAsync();

        busy[2].Answer(3);
        another.Answer(4);

        (await Task.WhenAll(answers).WaitAsync(RealTime, Cancellation.Token)).Should().Equal(1, 2, 3, 4);
    }

    [Fact]
    public async Task A_Reader_Who_Leaves_Gives_Up_Their_Place_Without_Using_A_Turn()
    {
        using var gate = Gate(mostAtOnce: 1);
        using var leaving = new CancellationTokenSource();
        var first = new HeldQuestion();
        var abandoned = new HeldQuestion();
        var next = new HeldQuestion();

        var firstAnswer = Ask(gate, Guid.NewGuid(), first.ReadAsync);
        var abandonedAnswer = gate.ReadAsync(Guid.NewGuid(), Question, abandoned.ReadAsync, leaving.Token);
        var nextAnswer = Ask(gate, Guid.NewGuid(), next.ReadAsync);

        await leaving.CancelAsync();

        await abandonedAnswer.Invoking(answer => answer.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        first.Answer(1);
        await next.AskedAsync();
        next.Answer(3);

        (await firstAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(1);
        (await nextAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(3);
        abandoned.WasAsked.Should().BeFalse();
        _log.Collector.Count.Should().Be(0, "a reader leaving is not the store being busy");
    }

    /// <summary>
    /// The line is counted for every account together and for each account, and a question that finds
    /// either full is turned away at once, before it is asked and without waiting.
    /// </summary>
    /// <param name="oneAccount">Whether every question is one account's, which fills that account's line.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Question_Arriving_At_A_Full_Line_Is_Told_At_Once_That_The_Store_Is_Busy(bool oneAccount)
    {
        using var gate = Gate(mostAtOnce: 1, mostWaiting: 1);
        var account = Guid.NewGuid();
        var first = new HeldQuestion();
        var waiting = new HeldQuestion();
        var turnedAway = new HeldQuestion();

        var firstAnswer = Ask(gate, account, first.ReadAsync);
        var waitingAnswer = Ask(gate, oneAccount ? account : Guid.NewGuid(), waiting.ReadAsync);
        var turnedAwayAnswer = Ask(gate, oneAccount ? account : Guid.NewGuid(), turnedAway.ReadAsync);

        turnedAwayAnswer.IsFaulted.Should().BeTrue();
        await turnedAwayAnswer.Invoking(answer => answer.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<TelemetryStoreBusyException>();

        first.Answer(1);
        await waiting.AskedAsync();
        waiting.Answer(2);

        (await Task.WhenAll(firstAnswer, waitingAnswer).WaitAsync(RealTime, Cancellation.Token)).Should().Equal(1, 2);
        turnedAway.WasAsked.Should().BeFalse();
        Logged().Should().Equal(
            "GetOverviewAsync found 1 questions already waiting for the telemetry store; the reader is asked to come back.");
    }

    /// <summary>
    /// A question waits for its turn only so long, and is then told the store is busy. One that had its
    /// turn by then is not cut short, and the place given up is nobody's loss.
    /// </summary>
    [Fact]
    public async Task A_Question_Still_Without_A_Turn_When_Its_Wait_Runs_Out_Is_Told_The_Store_Is_Busy()
    {
        using var gate = Gate(mostAtOnce: 1);
        var first = new HeldQuestion();
        var waiting = new HeldQuestion();
        var later = new HeldQuestion();

        var firstAnswer = Ask(gate, Guid.NewGuid(), first.ReadAsync);
        var waitingAnswer = Ask(gate, Guid.NewGuid(), waiting.ReadAsync);

        _clock.Advance(LongestWait - Tick);
        waitingAnswer.IsCompleted.Should().BeFalse();

        _clock.Advance(Tick);
        await waitingAnswer.Invoking(answer => answer.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<TelemetryStoreBusyException>();

        var laterAnswer = Ask(gate, Guid.NewGuid(), later.ReadAsync);

        first.Answer(1);
        await later.AskedAsync();
        later.Answer(3);

        (await firstAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(1);
        (await laterAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(3);
        waiting.WasAsked.Should().BeFalse();
        Logged().Should().Equal(
            "GetOverviewAsync was still waiting for a turn at the telemetry store 00:00:30 after it was asked; "
            + "the reader is asked to come back.");
    }

    [Fact]
    public async Task A_Question_That_Fails_Is_Not_Asked_Again_And_Gives_Its_Turn_Back()
    {
        using var gate = Gate(mostAtOnce: 1);
        var failing = new HeldQuestion();
        var next = new HeldQuestion();
        var fault = new InvalidOperationException("The statement could not be read.");

        var failingAnswer = Ask(gate, Guid.NewGuid(), failing.ReadAsync);
        var nextAnswer = Ask(gate, Guid.NewGuid(), next.ReadAsync);

        failing.Fail(fault);

        (await failingAnswer.Invoking(answer => answer.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(fault);

        await next.AskedAsync();
        next.Answer(2);

        (await nextAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(2);
        failing.TimesAsked.Should().Be(1);
    }

    [Fact]
    public async Task A_Question_The_Store_Had_No_Room_For_Is_Asked_Again_After_A_Pause()
    {
        using var gate = Gate(mostAtOnce: 1);
        var question = new TurnedAwayQuestion(StoreFull(), refusals: 2);

        var answer = Ask(gate, Guid.NewGuid(), question.ReadAsync);

        await _clock.BegunAsync(FirstPause);
        _clock.Advance(FirstPause - Tick);
        question.TimesAsked.Should().Be(1);

        _clock.Advance(Tick);
        await _clock.BegunAsync(SecondPause);
        _clock.Advance(SecondPause - Tick);
        question.TimesAsked.Should().Be(2);

        _clock.Advance(Tick);

        (await answer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(EventualAnswer);
        question.TimesAsked.Should().Be(3);
    }

    /// <summary>
    /// The store has room for the questions of everybody else while one it turned away pauses, and the
    /// question that paused takes its place in the line again afterwards.
    /// </summary>
    [Fact]
    public async Task A_Question_Turned_Away_Holds_No_Turn_While_It_Pauses()
    {
        using var gate = Gate(mostAtOnce: 1);
        var turnedAway = new TurnedAwayQuestion(StoreFull(), refusals: 1);
        var other = new HeldQuestion();

        var turnedAwayAnswer = Ask(gate, Guid.NewGuid(), turnedAway.ReadAsync);

        await _clock.BegunAsync(FirstPause);

        var otherAnswer = Ask(gate, Guid.NewGuid(), other.ReadAsync);

        await other.AskedAsync();

        _clock.Advance(FirstPause);
        turnedAwayAnswer.IsCompleted.Should().BeFalse("its turn is held by the question asked while it paused");

        other.Answer(2);

        (await turnedAwayAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(EventualAnswer);
        (await otherAnswer.WaitAsync(RealTime, Cancellation.Token)).Should().Be(2);
    }

    /// <summary>
    /// After the last refusal the reader is asked to come back. Every refusal is written down once, by
    /// what was asked and never by anything it was about.
    /// </summary>
    [Fact]
    public async Task A_Question_The_Store_Turns_Away_Every_Time_Ends_With_The_Store_Busy()
    {
        using var gate = Gate(mostAtOnce: 1);
        var refusal = StoreFull();
        var question = new TurnedAwayQuestion(refusal, refusals: TelemetryReadGate.MostAttempts);

        var answer = Ask(gate, Guid.NewGuid(), question.ReadAsync);

        await _clock.BegunAsync(FirstPause);
        _clock.Advance(FirstPause);
        await _clock.BegunAsync(SecondPause);
        _clock.Advance(SecondPause);

        (await answer.Invoking(busy => busy.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<TelemetryStoreBusyException>()).Which.InnerException.Should().BeSameAs(refusal);

        question.TimesAsked.Should().Be(TelemetryReadGate.MostAttempts);
        Logged().Should().Equal(
            "The telemetry store turned GetOverviewAsync away for MemorySpokenFor on attempt 1; asking again in 00:00:00.5000000.",
            "The telemetry store turned GetOverviewAsync away for MemorySpokenFor on attempt 2; asking again in 00:00:01.5000000.",
            "The telemetry store turned GetOverviewAsync away 3 times, the last for MemorySpokenFor; the reader is asked to come back.");
    }

    [Fact]
    public async Task A_Question_Too_Large_For_Its_Own_Allowance_Is_Not_Asked_Again()
    {
        using var gate = Gate(mostAtOnce: 1);
        var refusal = Refused(241, OwnAllowanceSpent);
        var question = new TurnedAwayQuestion(refusal, refusals: 1);

        var answer = Ask(gate, Guid.NewGuid(), question.ReadAsync);

        (await answer.Invoking(failed => failed.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<ClickHouseServerException>()).Which.Should().BeSameAs(refusal);

        question.TimesAsked.Should().Be(1);
        _log.Collector.Count.Should().Be(0);
    }

    [Fact]
    public async Task A_Reader_Who_Leaves_While_Their_Question_Pauses_Is_Not_Told_The_Store_Is_Busy()
    {
        using var gate = Gate(mostAtOnce: 1);
        using var leaving = new CancellationTokenSource();
        var question = new TurnedAwayQuestion(StoreFull(), refusals: 1);

        var answer = gate.ReadAsync(Guid.NewGuid(), Question, question.ReadAsync, leaving.Token);

        await _clock.BegunAsync(FirstPause);
        await leaving.CancelAsync();

        await answer.Invoking(left => left.WaitAsync(RealTime, Cancellation.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        question.TimesAsked.Should().Be(1);
    }

    /// <summary>
    /// Only a refusal a pause could change is taken to be the store being busy: the memory of every
    /// question together, too many questions, or the store judging itself overloaded. A question that
    /// outgrows its own allowance would outgrow it however often it was asked, and a question the store
    /// could not make sense of stays a fault to be seen. The memory refusals are worded as the store
    /// words them.
    /// </summary>
    /// <param name="code">The store's code for the refusal.</param>
    /// <param name="message">What the store said.</param>
    /// <param name="refusal">How it is read, where it is the store being busy.</param>
    [Theory]
    [InlineData(
        241,
        "Code: 241. DB::Exception: (total) memory limit exceeded: would use 1.50 GiB (attempt to allocate chunk of 4.00 MiB bytes), "
        + "current RSS: 1.45 GiB, maximum: 1.50 GiB. OvercommitTracker decision: Query was selected to stop by OvercommitTracker. "
        + "(MEMORY_LIMIT_EXCEEDED)",
        nameof(TelemetryReadGate.Refusal.MemorySpokenFor))]
    [InlineData(241, OwnAllowanceSpent, null)]
    [InlineData(
        202,
        "Code: 202. DB::Exception: Too many simultaneous queries. Maximum: 64. (TOO_MANY_SIMULTANEOUS_QUERIES)",
        nameof(TelemetryReadGate.Refusal.TooManyQuestions))]
    [InlineData(
        745,
        "Code: 745. DB::Exception: The server is overloaded. (SERVER_OVERLOADED)",
        nameof(TelemetryReadGate.Refusal.Overloaded))]
    [InlineData(
        60,
        "Code: 60. DB::Exception: Unknown table expression identifier 'events'. (UNKNOWN_TABLE)",
        null)]
    [InlineData(
        159,
        "Code: 159. DB::Exception: Timeout exceeded: elapsed 100.0 seconds, maximum: 100. (TIMEOUT_EXCEEDED)",
        null)]
    public void The_Store_Is_Taken_To_Be_Busy_Only_Where_A_Pause_Could_Change_Its_Answer(
        int code,
        string message,
        string? refusal)
    {
        var read = TelemetryReadGate.RefusalOf(Refused(code, message));

        (read?.ToString()).Should().Be(refusal);
    }

    [Fact]
    public void A_Store_That_Cannot_Be_Reached_Is_Taken_To_Be_Busy_And_Nothing_Else_Is()
    {
        TelemetryReadGate.RefusalOf(new HttpRequestException("Connection refused (clickhouse:8123)"))
            .Should().Be(TelemetryReadGate.Refusal.Unreachable);

        TelemetryReadGate.RefusalOf(new OperationCanceledException()).Should().BeNull();
        TelemetryReadGate.RefusalOf(new InvalidOperationException()).Should().BeNull();
    }

    private static ClickHouseServerException StoreFull() =>
        Refused(
            241,
            "Code: 241. DB::Exception: (total) memory limit exceeded: would use 1.50 GiB, maximum: 1.50 GiB. "
            + "OvercommitTracker decision: Query was selected to stop by OvercommitTracker. (MEMORY_LIMIT_EXCEEDED)");

    private static ClickHouseServerException Refused(int code, string message) => new(message, "SELECT 1", code);

    private static Task<int> Ask(TelemetryReadGate gate, Guid account, Func<CancellationToken, Task<int>> read) =>
        gate.ReadAsync(account, Question, read, Cancellation.Token);

    private TelemetryReadGate Gate(int mostAtOnce, int? mostAtOncePerAccount = null, int mostWaiting = 256) =>
        new(
            Options.Create(new TelemetryReadOptions
            {
                MostAtOnce = mostAtOnce,
                MostAtOncePerAccount = mostAtOncePerAccount,
                MostWaiting = mostWaiting,
                MostWait = LongestWait,
            }),
            _clock,
            _log);

    private IEnumerable<string> Logged() => _log.Collector.GetSnapshot().Select(line => line.Message);

    /// <summary>
    /// A question the test answers, refuses or holds open, and which says whether it was asked.
    /// </summary>
    private sealed class HeldQuestion
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<int> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _timesAsked;

        public bool WasAsked => _asked.Task.IsCompleted;

        public int TimesAsked => Volatile.Read(ref _timesAsked);

        public Task AskedAsync() => _asked.Task.WaitAsync(RealTime, Cancellation.Token);

        public Task<int> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _timesAsked);
            _asked.TrySetResult();

            return _answer.Task;
        }

        public void Answer(int answer) => _answer.SetResult(answer);

        public void Fail(Exception fault) => _answer.SetException(fault);
    }

    /// <summary>
    /// A question the store turns away a given number of times, and answers after that.
    /// </summary>
    /// <param name="refusal">What the store says each time it turns the question away.</param>
    /// <param name="refusals">How many times it does.</param>
    private sealed class TurnedAwayQuestion(Exception refusal, int refusals)
    {
        private int _timesAsked;

        public int TimesAsked => Volatile.Read(ref _timesAsked);

        public Task<int> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Interlocked.Increment(ref _timesAsked) <= refusals
                ? Task.FromException<int>(refusal)
                : Task.FromResult(EventualAnswer);
        }
    }

    /// <summary>
    /// The fake clock, telling a test what has begun waiting on it.
    /// </summary>
    /// <remarks>
    /// A question pauses after the store turns it away, on whichever thread was moving the clock when
    /// its previous pause ended. A test waits for the next pause to have begun before moving the clock
    /// again, because a pause begun a moment after the clock moved would still have all of its time to
    /// run.
    /// </remarks>
    private sealed class WatchedClock : TimeProvider
    {
        private readonly FakeTimeProvider _clock = new();
        private readonly Channel<TimeSpan> _begun = Channel.CreateUnbounded<TimeSpan>();

        public override TimeZoneInfo LocalTimeZone => _clock.LocalTimeZone;

        public override long TimestampFrequency => _clock.TimestampFrequency;

        public override DateTimeOffset GetUtcNow() => _clock.GetUtcNow();

        public override long GetTimestamp() => _clock.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _clock.CreateTimer(callback, state, dueTime, period);

            _begun.Writer.TryWrite(dueTime);

            return timer;
        }

        public void Advance(TimeSpan by) => _clock.Advance(by);

        /// <summary>Waits until something has begun waiting on the clock for as long as given.</summary>
        /// <param name="wait">How long it waits.</param>
        /// <returns>Completes once it has begun.</returns>
        public async Task BegunAsync(TimeSpan wait)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation.Token);

            patience.CancelAfter(RealTime);

            while (await _begun.Reader.ReadAsync(patience.Token) != wait)
            {
                // Something else began waiting first, such as how long the question may wait for a turn.
            }
        }
    }
}
