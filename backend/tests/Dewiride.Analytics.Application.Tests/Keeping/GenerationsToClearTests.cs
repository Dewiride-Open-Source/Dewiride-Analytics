using System.Collections.Immutable;
using Dewiride.Analytics.Application.Keeping;

namespace Dewiride.Analytics.Application.Tests.Keeping;

/// <summary>
/// Covers which kept rows are deleted: only rows no reader will take again, and only once a reader
/// that took them just before has had time to finish.
/// </summary>
public sealed class GenerationsToClearTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Day = new(2026, 3, 12);

    private static readonly DayTally Tally = new(120, 7);

    [Fact]
    public void A_Generation_Began_At_The_Instant_It_Was_Minted()
    {
        var minted = new DateTimeOffset(2026, 3, 15, 11, 59, 58, 123, TimeSpan.Zero);

        GenerationsToClear.BeganAt(Guid.CreateVersion7(minted)).Should().Be(minted);
    }

    [Fact]
    public void The_Generation_A_Day_Is_Read_From_Is_Never_Cleared()
    {
        var current = Generation(hoursAgo: 5);

        Choose([Record(Day, current, hoursAgo: 5)], [new(Day, current)]).Should().BeEmpty();
    }

    [Fact]
    public void A_Replaced_Generation_Is_Cleared_Once_Its_Readers_Have_Had_Time_To_Finish()
    {
        var replaced = Generation(hoursAgo: 5);
        var current = Generation(hoursAgo: 1);

        Choose([Record(Day, current, hoursAgo: 1)], [new(Day, replaced), new(Day, current)])
            .Should().Equal(new KeptGeneration(Day, replaced));
    }

    /// <summary>A question that read the older record just before it was replaced may still be reading its rows.</summary>
    [Fact]
    public void A_Replaced_Generation_Is_Left_While_A_Reader_May_Still_Be_Reading_It()
    {
        var replaced = Generation(hoursAgo: 5);
        var current = Generation(minutesAgo: 31);
        var recorded = Now - GenerationsToClear.Grace + TimeSpan.FromMilliseconds(1);

        Choose([new(Day, current, "current", Tally, recorded)], [new(Day, replaced), new(Day, current)])
            .Should().BeEmpty();
        Choose([new(Day, current, "current", Tally, Now - GenerationsToClear.Grace)], [new(Day, replaced), new(Day, current)])
            .Should().Equal(new KeptGeneration(Day, replaced));
    }

    /// <summary>Rows written by a working-out still under way, here or on another engine, have no record yet.</summary>
    [Fact]
    public void A_Generation_Still_Being_Written_Is_Left_Alone()
    {
        var current = Generation(hoursAgo: 5);
        var writing = Generation(minutesAgo: 5);

        Choose([Record(Day, current, hoursAgo: 5)], [new(Day, current), new(Day, writing)]).Should().BeEmpty();
        Choose([], [new(Day, writing)]).Should().BeEmpty();
    }

    [Fact]
    public void A_Generation_That_Stopped_Before_It_Was_Recorded_Is_Cleared_Once_It_Could_No_Longer_Be_Running()
    {
        var stopped = Generation(hoursAgo: 2);

        Choose([], [new(Day, stopped)]).Should().Equal(new KeptGeneration(Day, stopped));
    }

    /// <summary>
    /// A stretch writes one generation for all its days, and a later working-out may replace it for some
    /// of them only.
    /// </summary>
    [Fact]
    public void A_Generation_Is_Cleared_Only_From_The_Days_It_No_Longer_Answers_For()
    {
        var stretch = Generation(hoursAgo: 5);
        var redone = Generation(hoursAgo: 1);
        var dayBefore = Day.AddDays(-1);

        Choose(
                [Record(dayBefore, redone, hoursAgo: 1), Record(Day, stretch, hoursAgo: 5)],
                [new(dayBefore, stretch), new(dayBefore, redone), new(Day, stretch)])
            .Should().Equal(new KeptGeneration(dayBefore, stretch));
    }

    private static ImmutableArray<KeptGeneration> Choose(KeptDay[] kept, KeptGeneration[] present) =>
        GenerationsToClear.Choose(kept.ToImmutableDictionary(day => day.Day), [.. present], Now);

    private static Guid Generation(int hoursAgo = 0, int minutesAgo = 0) =>
        Guid.CreateVersion7(Now.AddHours(-hoursAgo).AddMinutes(-minutesAgo));

    private static KeptDay Record(DateOnly day, Guid generation, int hoursAgo) =>
        new(day, generation, "current", Tally, Now.AddHours(-hoursAgo));
}
