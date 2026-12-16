using System.Collections.Immutable;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Dewiride.Analytics.Application.Tests.Keeping;

/// <summary>
/// Covers one run of keeping a website's days worked out: what is worked out, in what order, what is
/// written with it, and what is cleared away.
/// </summary>
public sealed class ActivityKeepingTests
{
    private const string Fingerprint = "current";

    private static readonly Guid SiteId = Guid.Parse("0197c0de-0000-7000-8000-000000000001");

    /// <summary>Midday on 15 March, when 13 March is the newest settled day.</summary>
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly SiteRegistration Site = new(SiteId, "example.com", Now.AddMonths(-3), "Etc/UTC");

    private static readonly TimeSpan Idle = new ClassificationOptions().IdleTimeout;

    private static readonly DayTally Tally = new(120, 7);

    private readonly ISiteRoster _roster = Substitute.For<ISiteRoster>();
    private readonly IActivityKeeper _keeper = Substitute.For<IActivityKeeper>();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeLogger<ActivityKeeping> _logger = new();

    public ActivityKeepingTests()
    {
        _roster.WhileItExistsAsync(SiteId, Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => DoneAsync(call.Arg<Func<CancellationToken, Task>>(), call.Arg<CancellationToken>()));
        _keeper.FingerprintFor(Idle).Returns(Fingerprint);
        _keeper.FirstReportDayAsync(SiteId, Arg.Any<CancellationToken>()).Returns(Day(1));
        _keeper.ReadKeptAsync(SiteId, Arg.Any<CancellationToken>()).Returns(ImmutableArray<KeptDay>.Empty);
        _keeper.SurveyAsync(SiteId, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Idle, Arg.Any<CancellationToken>())
            .Returns(call => Surveyed(call.ArgAt<DateOnly>(1), call.ArgAt<DateOnly>(2), _ => Tally));
        _keeper.ListGenerationsAsync(SiteId, Arg.Any<CancellationToken>()).Returns(ImmutableArray<KeptGeneration>.Empty);
    }

    [Fact]
    public async Task A_Website_That_Never_Sent_A_Report_Has_Nothing_Worked_Out()
    {
        _keeper.FirstReportDayAsync(SiteId, Arg.Any<CancellationToken>()).Returns((DateOnly?)null);

        (await CatchUpAsync(verify: true)).Should().Be(KeepingProgress.CaughtUp);

        await _keeper.DidNotReceive().SurveyAsync(
            Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await _keeper.DidNotReceive().KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_Website_Whose_First_Day_Has_Not_Settled_Has_Nothing_Worked_Out()
    {
        _keeper.FirstReportDayAsync(SiteId, Arg.Any<CancellationToken>()).Returns(Day(14));

        await CatchUpAsync(verify: false);

        await _keeper.DidNotReceive().KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The newest days go first, a week to a statement, each stretch carrying the tally of every one of
    /// its days so the record written with it says which reports it was worked out from.
    /// </summary>
    [Fact]
    public async Task Days_Nobody_Has_Kept_Are_Worked_Out_The_Newest_First_A_Week_At_A_Time()
    {
        (await CatchUpAsync(verify: false)).Should().Be(KeepingProgress.CaughtUp);

        Stretches().Should().Equal((Day(7), Day(13)), (Day(1), Day(6)));
        Kept()[0].Tallies.Should().HaveCount(7).And.OnlyContain(day => day.Value == Tally);
        Kept().Should().OnlyContain(stretch => stretch.SiteId == SiteId && stretch.IdleTimeout == Idle);
    }

    [Fact]
    public async Task No_More_Days_Than_A_Run_Allows_Are_Worked_Out()
    {
        _keeper.FirstReportDayAsync(SiteId, Arg.Any<CancellationToken>()).Returns(new DateOnly(2026, 1, 1));

        (await CatchUpAsync(verify: false)).Should().Be(KeepingProgress.Behind);

        Stretches().Should().Equal((Day(7), Day(13)), (Day(0), Day(6)));
    }

    /// <summary>
    /// Tallied after the working-out, a report corrected in between would be recorded as included in a
    /// day worked out without it, and the day would never be worked out again.
    /// </summary>
    [Fact]
    public async Task The_Reports_Are_Tallied_Before_The_Days_Are_Worked_Out()
    {
        await CatchUpAsync(verify: false);

        Received.InOrder(() =>
        {
            _keeper.SurveyAsync(SiteId, Day(1), Day(13), Idle, Arg.Any<CancellationToken>());
            _keeper.KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
            _keeper.KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Between_Comparisons_Only_The_Days_Chosen_Are_Tallied()
    {
        Keeping([.. Enumerable.Range(1, 11).Select(day => Record(day, Fingerprint, Tally))]);

        await CatchUpAsync(verify: false);

        await _keeper.Received(1).SurveyAsync(SiteId, Day(12), Day(13), Idle, Arg.Any<CancellationToken>());
        Stretches().Should().Equal((Day(12), Day(13)));
    }

    [Fact]
    public async Task A_Comparison_Tallies_Every_Day_And_Works_Out_Only_The_Ones_Whose_Reports_Changed()
    {
        var changed = Tally with { Checksum = 8 };

        Keeping([.. Enumerable.Range(1, 13).Select(day => Record(day, Fingerprint, Tally))]);
        _keeper.SurveyAsync(SiteId, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Idle, Arg.Any<CancellationToken>())
            .Returns(call => Surveyed(call.ArgAt<DateOnly>(1), call.ArgAt<DateOnly>(2), day => day == Day(5) ? changed : Tally));

        (await CatchUpAsync(verify: true)).Should().Be(KeepingProgress.CaughtUp);

        await _keeper.Received(1).SurveyAsync(SiteId, Day(1), Day(13), Idle, Arg.Any<CancellationToken>());
        Stretches().Should().Equal((Day(5), Day(5)));
        Kept()[0].Tallies.Should().BeEquivalentTo(new Dictionary<DateOnly, DayTally> { [Day(5)] = changed });
    }

    [Fact]
    public async Task Days_Worked_Out_By_Other_Statements_Are_Worked_Out_Again()
    {
        Keeping([.. Enumerable.Range(1, 13).Select(day => Record(day, "earlier", Tally))]);

        await CatchUpAsync(verify: false);

        Stretches().Should().Equal((Day(7), Day(13)), (Day(1), Day(6)));
    }

    /// <summary>A day's working-out is no reason to give up on the days after it, which are read as much.</summary>
    [Fact]
    public async Task A_Stretch_That_Fails_Is_Logged_And_Does_Not_Stop_The_Others()
    {
        _keeper.KeepAsync(Arg.Is<DayStretch>(stretch => stretch.Last == Day(13)), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("The store went away."));

        (await CatchUpAsync(verify: false)).Should().Be(KeepingProgress.Failed);

        Stretches().Should().Equal((Day(7), Day(13)), (Day(1), Day(6)));
        _logger.Collector.GetSnapshot().Should().Contain(record =>
            record.Id.Id == 5602 && record.Level == LogLevel.Error);
    }

    /// <summary>A statement the client gave up on is a stretch that failed like any other.</summary>
    [Fact]
    public async Task A_Stretch_Whose_Statement_Times_Out_Does_Not_Stop_The_Others()
    {
        _keeper.KeepAsync(Arg.Is<DayStretch>(stretch => stretch.Last == Day(13)), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TaskCanceledException("The client stopped waiting.", new TimeoutException()));

        (await CatchUpAsync(verify: false)).Should().Be(KeepingProgress.Failed);

        Stretches().Should().Equal((Day(7), Day(13)), (Day(1), Day(6)));
    }

    [Fact]
    public async Task A_Website_Removed_While_Its_Days_Were_Worked_Out_Keeps_No_More_Of_Them()
    {
        _roster.WhileItExistsAsync(SiteId, Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(false);

        (await CatchUpAsync(verify: false)).Should().Be(KeepingProgress.CaughtUp, "nothing of a website that is gone is needed again");

        await _roster.Received(1).WhileItExistsAsync(
            SiteId, Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>());
        await _keeper.DidNotReceive().KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shutting_Down_Stops_The_Run()
    {
        using var stopping = new CancellationTokenSource();

        _keeper.KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await stopping.CancelAsync();
                await Task.FromCanceled(stopping.Token);
            });

        var run = () => Run().CatchUpAsync(Site, verify: false, stopping.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        await _keeper.Received(1).KeepAsync(Arg.Any<DayStretch>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_Comparison_Clears_The_Rows_A_Newer_Working_Out_Replaced()
    {
        var replaced = Guid.CreateVersion7(Now.AddHours(-5));
        var current = Guid.CreateVersion7(Now.AddHours(-2));
        KeptGeneration[] cleared = [new(Day(4), replaced)];

        Keeping([.. Enumerable.Range(1, 13).Select(day => Record(day, Fingerprint, Tally) with { Generation = current })]);
        _keeper.ListGenerationsAsync(SiteId, Arg.Any<CancellationToken>())
            .Returns([new KeptGeneration(Day(4), replaced), new KeptGeneration(Day(4), current)]);

        await CatchUpAsync(verify: true);

        await _keeper.Received(1).ClearAsync(
            SiteId,
            Arg.Is<ImmutableArray<KeptGeneration>>(generations => generations.SequenceEqual(cleared)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Between_Comparisons_Nothing_Is_Cleared()
    {
        await CatchUpAsync(verify: false);

        await _keeper.DidNotReceive().ListGenerationsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _keeper.DidNotReceive().ClearAsync(
            Arg.Any<Guid>(), Arg.Any<ImmutableArray<KeptGeneration>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nothing_To_Clear_Asks_The_Store_To_Delete_Nothing()
    {
        await CatchUpAsync(verify: true);

        await _keeper.Received(1).ListGenerationsAsync(SiteId, Arg.Any<CancellationToken>());
        await _keeper.DidNotReceive().ClearAsync(
            Arg.Any<Guid>(), Arg.Any<ImmutableArray<KeptGeneration>>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Rows nobody reads cost only space, so a clearing that fails waits for the next comparison.</summary>
    [Fact]
    public async Task A_Clearing_That_Fails_Is_Logged_And_Not_Thrown()
    {
        _keeper.ListGenerationsAsync(SiteId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("The store went away."));

        await CatchUpAsync(verify: true);

        _logger.Collector.GetSnapshot().Should().Contain(record =>
            record.Id.Id == 5604 && record.Level == LogLevel.Warning);
    }

    private Task<KeepingProgress> CatchUpAsync(bool verify) => Run().CatchUpAsync(Site, verify, TestContext.Current.CancellationToken);

    private ActivityKeeping Run() =>
        new(
            _roster,
            _keeper,
            Options.Create(new ActivityKeepingOptions()),
            Options.Create(new ClassificationOptions()),
            _clock,
            _logger);

    private void Keeping(KeptDay[] days) =>
        _keeper.ReadKeptAsync(SiteId, Arg.Any<CancellationToken>()).Returns([.. days]);

    /// <summary>What the website's roster does while the website exists: the work, and then yes.</summary>
    private static async Task<bool> DoneAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        await work(cancellationToken);

        return true;
    }

    private static ImmutableArray<SurveyedDay> Surveyed(DateOnly first, DateOnly last, Func<DateOnly, DayTally> tally) =>
        [.. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset => first.AddDays(offset)).Select(day => new SurveyedDay(day, tally(day)))];

    private static DateOnly Day(int day) => new DateOnly(2026, 3, 1).AddDays(day - 1);

    private static KeptDay Record(int day, string fingerprint, DayTally tally) =>
        new(Day(day), Guid.CreateVersion7(Now.AddHours(-2)), fingerprint, tally, Now.AddHours(-2));

    /// <summary>Every stretch the keeper was asked to work out, in the order it was asked.</summary>
    private DayStretch[] Kept() =>
    [
        .. _keeper.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IActivityKeeper.KeepAsync))
            .Select(call => (DayStretch)call.GetArguments()[0]!),
    ];

    private (DateOnly First, DateOnly Last)[] Stretches() => [.. Kept().Select(stretch => (stretch.First, stretch.Last))];
}
