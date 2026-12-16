using System.Collections.Immutable;
using Dewiride.Analytics.Api.Startup;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Dewiride.Analytics.Api.Tests.Startup;

/// <summary>
/// Covers the background work that keeps every website's settled days worked out.
/// </summary>
/// <remarks>
/// Every host the stores are tested against switches it off, so it is driven here on its own, over
/// substitutes for the stores and a clock the test moves. Whether a run compared a website's kept days
/// with its reports shows in whether it listed what was written for that website, which only a
/// comparison does.
/// </remarks>
public sealed class ActivityKeepingWorkerTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VerifyEvery = TimeSpan.FromMinutes(20);

    private static readonly SiteRegistration First =
        new(Guid.Parse("0197c0de-0000-7000-8000-000000000001"), "first.example", Start.AddMonths(-3), "Etc/UTC");

    private static readonly SiteRegistration Second =
        new(Guid.Parse("0197c0de-0000-7000-8000-000000000002"), "second.example", Start.AddMonths(-3), "Etc/UTC");

    private readonly WorkerClock _clock = new(Start);
    private readonly ISiteRoster _roster = Substitute.For<ISiteRoster>();
    private readonly IActivityKeeper _keeper = Substitute.For<IActivityKeeper>();
    private readonly FakeLogger<ActivityKeepingWorker> _logger = new();
    private ServiceProvider? _services;
    private ActivityKeepingWorker? _worker;

    public ActivityKeepingWorkerTests()
    {
        _roster.ListAsync(Arg.Any<CancellationToken>()).Returns([First, Second]);
        _roster.WhileItExistsAsync(Arg.Any<Guid>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => DoneAsync(call.Arg<Func<CancellationToken, Task>>(), call.Arg<CancellationToken>()));
        _keeper.FingerprintFor(Arg.Any<TimeSpan>()).Returns("current");
        _keeper.FirstReportDayAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new DateOnly(2026, 3, 1));
        _keeper.ReadKeptAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ImmutableArray<KeptDay>.Empty);
        _keeper.SurveyAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(ImmutableArray<SurveyedDay>.Empty);
        _keeper.ListGenerationsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ImmutableArray<KeptGeneration>.Empty);
    }

    [Fact]
    public async Task The_First_Run_Comes_After_The_Start_Delay_And_Compares_Every_Website()
    {
        await StartAsync(enabled: true);
        await WorkerClock.EventuallyAsync(() => _clock.Timers == 1);

        _clock.Advance(StartDelay - TimeSpan.FromSeconds(1));
        await WorkerClock.QuietAsync();

        Runs(First.Id).Should().Be(0);

        _clock.Advance(TimeSpan.FromSeconds(2));

        await WorkerClock.EventuallyAsync(() => Compared(First.Id) == 1 && Compared(Second.Id) == 1);
    }

    /// <summary>
    /// A comparison reads every report a website holds, so the runs between work out only the days with
    /// no record or one written another way.
    /// </summary>
    [Fact]
    public async Task A_Website_Is_Compared_Again_Only_Once_The_Time_Between_Comparisons_Has_Passed()
    {
        await StartAsync(enabled: true);
        await FirstRunAsync();

        for (var run = 2; run <= 4; run++)
        {
            await NextRunAsync(run);
        }

        Compared(First.Id).Should().Be(1);
        Compared(Second.Id).Should().Be(1);

        await NextRunAsync(5);

        Compared(First.Id).Should().Be(2);
        Compared(Second.Id).Should().Be(2);
    }

    [Fact]
    public async Task A_Comparison_That_Failed_Is_Made_Again_On_The_Next_Run()
    {
        _keeper.SurveyAsync(First.Id, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromException<ImmutableArray<SurveyedDay>>(new InvalidOperationException("The store went away.")),
                Task.FromResult(ImmutableArray<SurveyedDay>.Empty));

        await StartAsync(enabled: true);
        await FirstRunAsync();

        Compared(First.Id).Should().Be(0);
        Compared(Second.Id).Should().Be(1);

        await NextRunAsync(2);

        Compared(First.Id).Should().Be(1);
        Compared(Second.Id).Should().Be(1);
    }

    /// <summary>
    /// Only a comparison finds the days whose reports changed, so one that leaves days over — here more
    /// than a run may work out — is made again on the next run rather than an hour later.
    /// </summary>
    [Fact]
    public async Task A_Comparison_That_Left_Days_Over_Is_Made_Again_On_The_Next_Run()
    {
        _keeper.FirstReportDayAsync(First.Id, Arg.Any<CancellationToken>()).Returns(new DateOnly(2026, 1, 1));

        await StartAsync(enabled: true);
        await FirstRunAsync();
        await NextRunAsync(2);

        Compared(First.Id).Should().Be(2);
        Compared(Second.Id).Should().Be(1);
    }

    /// <summary>A comparison whose days failed to be worked out left them to be found again.</summary>
    [Fact]
    public async Task A_Comparison_Whose_Days_Failed_To_Be_Worked_Out_Is_Made_Again_On_The_Next_Run()
    {
        _keeper.KeepAsync(Arg.Is<DayStretch>(stretch => stretch.SiteId == First.Id), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("The day was too large.")), Task.CompletedTask);

        await StartAsync(enabled: true);
        await FirstRunAsync();
        await NextRunAsync(2);
        await NextRunAsync(3);

        Compared(First.Id).Should().Be(2);
        Compared(Second.Id).Should().Be(1);
    }

    /// <summary>
    /// A website that fails again and again is passed over for longer each time, but never for longer
    /// than the time between comparisons — four runs here — so whatever made it fail can pass.
    /// </summary>
    [Fact]
    public async Task A_Website_That_Keeps_Failing_Is_Passed_Over_For_Longer_Each_Time()
    {
        _keeper.FirstReportDayAsync(First.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DateOnly?>(new InvalidOperationException("The store went away.")));

        await StartAsync(enabled: true);

        (await TriedOverAsync(12)).Should().Equal(1, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5);
    }

    [Fact]
    public async Task A_Website_That_Succeeds_Again_Is_No_Longer_Passed_Over()
    {
        var failing = Task.FromException<DateOnly?>(new InvalidOperationException("The store went away."));

        _keeper.FirstReportDayAsync(First.Id, Arg.Any<CancellationToken>())
            .Returns(failing, failing, failing, Task.FromResult<DateOnly?>(new DateOnly(2026, 3, 1)));

        await StartAsync(enabled: true);

        (await TriedOverAsync(10)).Should().Equal(1, 2, 2, 3, 3, 3, 3, 4, 5, 6);
    }

    /// <summary>
    /// A website whose days fail every time stops neither the websites after it nor the runs after it:
    /// without that, one such website would stop the whole engine two minutes after every start.
    /// </summary>
    [Fact]
    public async Task A_Website_That_Fails_Does_Not_Stop_The_Next_Or_The_Loop()
    {
        _keeper.FirstReportDayAsync(First.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DateOnly?>(new InvalidOperationException("The store went away.")));

        await StartAsync(enabled: true);
        await FirstRunAsync();
        await NextRunAsync(2);

        _worker!.ExecuteTask!.IsFaulted.Should().BeFalse();
        _logger.Collector.GetSnapshot().Should().Contain(record => record.Id.Id == 5607 && record.Level == LogLevel.Error);
    }

    [Fact]
    public async Task A_Run_That_Cannot_List_The_Websites_Does_Not_Stop_The_Engine()
    {
        _roster.ListAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromException<IReadOnlyList<SiteRegistration>>(new InvalidOperationException("The control plane is restarting.")),
            Task.FromResult<IReadOnlyList<SiteRegistration>>([First]));

        await StartAsync(enabled: true);
        await WorkerClock.EventuallyAsync(() => _clock.Timers == 1);

        _clock.Advance(StartDelay);
        await WorkerClock.EventuallyAsync(() => _logger.Collector.GetSnapshot().Any(record => record.Id.Id == 5609) && _clock.Timers == 2);

        _clock.Advance(Interval);
        await WorkerClock.EventuallyAsync(() => Runs(First.Id) == 1);

        _worker!.ExecuteTask!.IsFaulted.Should().BeFalse();
    }

    /// <summary>
    /// A website that leaves the list is forgotten; listed again, it is a website this process has not
    /// compared, and is compared on its first run back.
    /// </summary>
    [Fact]
    public async Task A_Website_No_Longer_Listed_Is_Forgotten()
    {
        _roster.ListAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<IReadOnlyList<SiteRegistration>>([First, Second]),
            Task.FromResult<IReadOnlyList<SiteRegistration>>([First]),
            Task.FromResult<IReadOnlyList<SiteRegistration>>([First, Second]));

        await StartAsync(enabled: true);
        await FirstRunAsync();

        _clock.Advance(Interval);
        await WorkerClock.EventuallyAsync(() => Runs(First.Id) == 2);

        _clock.Advance(Interval);
        await WorkerClock.EventuallyAsync(() => Runs(Second.Id) == 2);

        Compared(First.Id).Should().Be(1);
        Compared(Second.Id).Should().Be(2);
    }

    /// <summary>
    /// The host shutting down part-way through a run is not a failure, whether the statement in hand
    /// was cancelled or the store it was asking went down with the machine: this work says nothing of
    /// it, and ends rather than waiting for the next tick.
    /// </summary>
    /// <param name="ending">How the statement in hand ends once the host is stopping.</param>
    [Theory]
    [MemberData(nameof(Endings))]
    public async Task Shutting_Down_Part_Way_Through_A_Run_Is_Not_A_Failure(Exception ending)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _roster.ListAsync(Arg.Any<CancellationToken>()).Returns(async call =>
        {
            reached.TrySetResult();
            await WorkerClock.UntilCancelledAsync(call.Arg<CancellationToken>());

            throw ending;
#pragma warning disable CS0162 // A lambda that only ever throws still needs to say what it would have returned.
            return (IReadOnlyList<SiteRegistration>)[First];
#pragma warning restore CS0162
        });

        await StartAsync(enabled: true);
        await WorkerClock.EventuallyAsync(() => _clock.Timers == 1);

        _clock.Advance(StartDelay);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await _worker!.StopAsync(TestContext.Current.CancellationToken);

        _worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    /// <summary>How a statement ends once the host is stopping: cancelled, or its store gone.</summary>
    public static TheoryData<Exception> Endings =>
    [
        new OperationCanceledException("The host is stopping."),
        new InvalidOperationException("The store went down with the machine."),
    ];

    /// <summary>Switched off, nothing is worked out, and it says so.</summary>
    [Fact]
    public async Task Nothing_Is_Worked_Out_While_Switched_Off()
    {
        await StartAsync(enabled: false);
        await _worker!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        _clock.Advance(StartDelay + Interval);
        await WorkerClock.QuietAsync();

        _keeper.ReceivedCalls().Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().Contain(record => record.Id.Id == 5606 && record.Level == LogLevel.Information);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync(CancellationToken.None);
            _worker.Dispose();
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }

    private async Task StartAsync(bool enabled)
    {
        var settings = Options.Create(new ActivityKeepingOptions
        {
            Enabled = enabled,
            StartDelay = StartDelay,
            Interval = Interval,
            VerifyEvery = VerifyEvery,
        });

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton(_roster);
        services.AddSingleton(_keeper);
        services.AddSingleton(settings);
        services.AddSingleton(Options.Create(new ClassificationOptions()));
        services.AddLogging();
        services.AddScoped<ActivityKeeping>();

        _services = services.BuildServiceProvider();
        _worker = new ActivityKeepingWorker(
            _services.GetRequiredService<IServiceScopeFactory>(),
            settings,
            _clock,
            _logger);

        await _worker.StartAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Lets the first run happen and waits for it to finish with both websites.</summary>
    private async Task FirstRunAsync()
    {
        await WorkerClock.EventuallyAsync(() => _clock.Timers == 1);

        _clock.Advance(StartDelay);

        await WorkerClock.EventuallyAsync(() => Runs(Second.Id) == 1 && _clock.Timers == 2);
    }

    /// <summary>Lets one more run happen and waits for it to reach the last website.</summary>
    private async Task NextRunAsync(int run)
    {
        _clock.Advance(Interval);

        await WorkerClock.EventuallyAsync(() => Runs(Second.Id) == run);
    }

    /// <summary>Lets a number of runs happen, and says after each how many had tried the first website.</summary>
    private async Task<int[]> TriedOverAsync(int runs)
    {
        var tried = new int[runs];

        await FirstRunAsync();
        tried[0] = Runs(First.Id);

        for (var run = 2; run <= runs; run++)
        {
            await NextRunAsync(run);
            tried[run - 1] = Runs(First.Id);
        }

        return tried;
    }

    /// <summary>What the website's roster does while the website exists: the work, and then yes.</summary>
    private static async Task<bool> DoneAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        await work(cancellationToken);

        return true;
    }

    /// <summary>How many runs reached a website.</summary>
    private int Runs(Guid siteId) => Calls(nameof(IActivityKeeper.FirstReportDayAsync), siteId);

    /// <summary>How many runs compared a website's kept days with its reports and went on to clear what they replaced.</summary>
    private int Compared(Guid siteId) => Calls(nameof(IActivityKeeper.ListGenerationsAsync), siteId);

    private int Calls(string method, Guid siteId) =>
        _keeper.ReceivedCalls().Count(call =>
            call.GetMethodInfo().Name == method
            && (Guid)call.GetArguments()[0]! == siteId);
}
