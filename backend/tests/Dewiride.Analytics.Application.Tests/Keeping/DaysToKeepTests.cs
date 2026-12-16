using System.Collections.Immutable;
using Dewiride.Analytics.Application.Keeping;

namespace Dewiride.Analytics.Application.Tests.Keeping;

/// <summary>
/// Covers which of a website's days a run works out, and how they are shared between statements.
/// </summary>
/// <remarks>
/// A day kept is read in place of its reports, so the cases here are the ones that would have a screen
/// read something its reports no longer say: a day worked out before every report it depends on had
/// arrived, one worked out by different statements, and one whose reports changed afterwards.
/// </remarks>
public sealed class DaysToKeepTests
{
    private const string Fingerprint = "current";

    /// <summary>Midday on 15 March.</summary>
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    private static readonly DayTally Tally = new(120, 0x1234_5678_9abc_def0);

    private static readonly ImmutableDictionary<DateOnly, KeptDay> NothingKept =
        ImmutableDictionary<DateOnly, KeptDay>.Empty;

    /// <summary>
    /// A day's working-out reads up to a whole visit, an idle timeout and the half hour that settles whose
    /// a report was past its end, and waits ten minutes more for reports still on their way; 13 March's
    /// reads from half past eleven on 11 March up to one o'clock on 15 March.
    /// </summary>
    [Fact]
    public void The_Newest_Day_Worked_Out_Is_The_Last_Whose_Visits_Are_All_Over()
    {
        DaysToKeep.LastSettled(Now, Idle).Should().Be(new DateOnly(2026, 3, 13));
        DaysToKeep.ReadsTo(new DateOnly(2026, 3, 13), Idle)
            .Should().Be(new DateTimeOffset(2026, 3, 15, 1, 0, 0, TimeSpan.Zero));
        DaysToKeep.ReadsFrom(new DateOnly(2026, 3, 13))
            .Should().Be(new DateTimeOffset(2026, 3, 11, 23, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void A_Day_Settles_Ten_Minutes_After_The_Last_Instant_Its_Working_Out_Reads()
    {
        var settles = new DateTimeOffset(2026, 3, 15, 1, 10, 0, TimeSpan.Zero);

        DaysToKeep.LastSettled(settles, Idle).Should().Be(new DateOnly(2026, 3, 13));
        DaysToKeep.LastSettled(settles.AddTicks(-1), Idle).Should().Be(new DateOnly(2026, 3, 12));
    }

    /// <summary>A longer idle timeout lets a visit run on later, so a day waits that much longer.</summary>
    [Fact]
    public void A_Longer_Idle_Timeout_Keeps_A_Day_Waiting_Longer()
    {
        var settles = new DateTimeOffset(2026, 3, 15, 12, 40, 0, TimeSpan.Zero);

        DaysToKeep.LastSettled(settles, TimeSpan.FromHours(12)).Should().Be(new DateOnly(2026, 3, 13));
        DaysToKeep.LastSettled(settles.AddTicks(-1), TimeSpan.FromHours(12)).Should().Be(new DateOnly(2026, 3, 12));
    }

    [Fact]
    public void Days_Nobody_Has_Kept_Are_Chosen_The_Newest_First()
    {
        Choose(new DateOnly(2026, 3, 10), NothingKept)
            .Should().Equal(Days(13, 12, 11, 10));
    }

    [Fact]
    public void Nothing_Before_The_First_Report_Is_Chosen()
    {
        Choose(new DateOnly(2026, 3, 12), NothingKept).Should().Equal(Days(13, 12));
    }

    [Fact]
    public void A_Website_Whose_First_Report_Has_Not_Settled_Has_Nothing_Chosen()
    {
        Choose(new DateOnly(2026, 3, 14), NothingKept).Should().BeEmpty();
    }

    [Fact]
    public void A_Day_Kept_The_Way_This_Build_Works_It_Out_Is_Not_Chosen_Again()
    {
        var kept = Kept((13, Fingerprint, Tally), (12, Fingerprint, Tally));

        Choose(new DateOnly(2026, 3, 10), kept).Should().Equal(Days(11, 10));
    }

    /// <summary>
    /// A build whose statements work a day out differently, or an installation whose idle timeout
    /// changed, would otherwise read days that a working-out now would not produce.
    /// </summary>
    [Fact]
    public void A_Day_Kept_Another_Way_Is_Chosen_Again()
    {
        var kept = Kept((13, "earlier", Tally), (12, Fingerprint, Tally));

        Choose(new DateOnly(2026, 3, 12), kept).Should().Equal(Days(13));
    }

    [Fact]
    public void A_Day_Whose_Reports_Changed_Since_It_Was_Kept_Is_Chosen_Again()
    {
        var kept = Kept((13, Fingerprint, Tally), (12, Fingerprint, Tally));
        var held = Tallies((13, Tally), (12, Tally with { Checksum = Tally.Checksum + 1 }));

        Choose(new DateOnly(2026, 3, 12), kept, held).Should().Equal(Days(12));
    }

    [Fact]
    public void A_Day_Whose_Reports_Are_Unchanged_Is_Not_Chosen_Again()
    {
        var kept = Kept((13, Fingerprint, Tally), (12, Fingerprint, Tally));

        Choose(new DateOnly(2026, 3, 12), kept, Tallies((13, Tally), (12, Tally))).Should().BeEmpty();
    }

    /// <summary>Between comparisons, a day kept the current way is taken to say what its reports say.</summary>
    [Fact]
    public void Without_A_Tally_A_Kept_Day_Is_Taken_As_Unchanged()
    {
        var kept = Kept((13, Fingerprint, Tally), (12, Fingerprint, Tally with { Reports = 1 }));

        Choose(new DateOnly(2026, 3, 12), kept).Should().BeEmpty();
    }

    /// <summary>
    /// A quiet day is kept holding nothing, so a reader learns it was quiet without reading its reports;
    /// it stays kept while it stays quiet.
    /// </summary>
    [Fact]
    public void A_Day_Without_Reports_Is_Kept_And_Stays_Kept_While_It_Stays_Quiet()
    {
        Choose(new DateOnly(2026, 3, 13), NothingKept, Tallies()).Should().Equal(Days(13));
        Choose(new DateOnly(2026, 3, 13), Kept((13, Fingerprint, default)), Tallies()).Should().BeEmpty();
    }

    [Fact]
    public void A_Day_Whose_Every_Report_Was_Removed_Is_Chosen_Again()
    {
        Choose(new DateOnly(2026, 3, 13), Kept((13, Fingerprint, Tally)), Tallies()).Should().Equal(Days(13));
    }

    [Fact]
    public void No_More_Days_Than_The_Most_Are_Chosen()
    {
        DaysToKeep.Choose(new DateOnly(2026, 3, 1), NothingKept, Fingerprint, null, Now, Idle, most: 2)
            .Should().Equal(Days(13, 12));
    }

    /// <summary>
    /// The oldest of a day's reports go twelve months after a whole visit and half an hour before it began,
    /// and a day stops being worked out a day before that, while every report it reads is certainly still
    /// held.
    /// </summary>
    [Fact]
    public void A_Day_Whose_Reports_May_Already_Be_Going_Is_Never_Chosen()
    {
        var chosen = DaysToKeep.Choose(new DateOnly(2025, 1, 1), NothingKept, Fingerprint, null, Now, Idle, most: 400);

        chosen[^1].Should().Be(new DateOnly(2025, 3, 18));
        DaysToKeep.Countable(new DateOnly(2025, 3, 18), Now).Should().BeTrue();
        DaysToKeep.Countable(new DateOnly(2025, 3, 17), Now).Should().BeFalse();
    }

    [Fact]
    public void Neighbouring_Days_Share_A_Statement_Up_To_The_Most_Days()
    {
        var chosen = Days(13, 12, 11, 10, 9, 8, 7, 6);

        DaysToKeep.Stretches(chosen, Tallies(), mostDays: 7, mostReports: 1_000)
            .Should().Equal((Day(7), Day(13)), (Day(6), Day(6)));
    }

    [Fact]
    public void A_Day_Not_Chosen_Ends_A_Stretch()
    {
        DaysToKeep.Stretches(Days(13, 12, 10), Tallies(), mostDays: 7, mostReports: 1_000)
            .Should().Equal((Day(12), Day(13)), (Day(10), Day(10)));
    }

    [Fact]
    public void A_Stretch_Ends_Before_It_Would_Read_More_Than_The_Most_Reports()
    {
        var tallies = Tallies((13, new DayTally(600, 1)), (12, new DayTally(400, 2)), (11, new DayTally(1, 3)));

        DaysToKeep.Stretches(Days(13, 12, 11), tallies, mostDays: 7, mostReports: 1_000)
            .Should().Equal((Day(12), Day(13)), (Day(11), Day(11)));
    }

    [Fact]
    public void A_Day_That_Alone_Reads_More_Than_The_Most_Reports_Is_Still_Worked_Out_On_Its_Own()
    {
        var tallies = Tallies((13, new DayTally(5_000, 1)), (12, new DayTally(10, 2)));

        DaysToKeep.Stretches(Days(13, 12), tallies, mostDays: 7, mostReports: 1_000)
            .Should().Equal((Day(13), Day(13)), (Day(12), Day(12)));
    }

    [Fact]
    public void Nothing_Chosen_Is_No_Stretch()
    {
        DaysToKeep.Stretches([], Tallies(), mostDays: 7, mostReports: 1_000).Should().BeEmpty();
    }

    private static ImmutableArray<DateOnly> Choose(
        DateOnly firstReportDay,
        IReadOnlyDictionary<DateOnly, KeptDay> kept,
        IReadOnlyDictionary<DateOnly, DayTally>? held = null) =>
        DaysToKeep.Choose(firstReportDay, kept, Fingerprint, held, Now, Idle, most: 14);

    private static DateOnly Day(int day) => new(2026, 3, day);

    private static ImmutableArray<DateOnly> Days(params int[] days) => [.. days.Select(Day)];

    private static ImmutableDictionary<DateOnly, KeptDay> Kept(params (int Day, string Fingerprint, DayTally Tally)[] days) =>
        days.ToImmutableDictionary(
            day => Day(day.Day),
            day => new KeptDay(Day(day.Day), Guid.CreateVersion7(Now.AddHours(-2)), day.Fingerprint, day.Tally, Now.AddHours(-2)));

    private static ImmutableDictionary<DateOnly, DayTally> Tallies(params (int Day, DayTally Tally)[] days) =>
        days.ToImmutableDictionary(day => Day(day.Day), day => day.Tally);
}
