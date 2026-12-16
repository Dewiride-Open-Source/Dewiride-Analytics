using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

namespace Dewiride.Analytics.SqlTests;

/// <summary>
/// Decides how far a stretch a screen counts is read from kept rows, and which of them.
/// </summary>
/// <remarks>
/// A wrong answer here is a wrong figure on every screen: a day read from kept rows that hold only some
/// of its reports counts too few, and rows read both kept and from the reports beneath them count twice.
/// </remarks>
public sealed class KeptCoverageTests
{
    /// <summary>The day of the oldest report the website holds.</summary>
    private static readonly DateOnly FirstReport = May(1);

    /// <summary>The 4th to the 7th of May 2026, UTC, as a screen asks for four whole days.</summary>
    private static readonly TimeRange FourDays = new(Midnight(May(4)), Midnight(May(8)));

    [Fact]
    public void Nothing_Kept_Counts_The_Whole_Stretch_From_Its_Reports()
    {
        var reports = KeptCoverage.Nothing.ForReports(FourDays);
        var visits = KeptCoverage.Nothing.ForVisits(FourDays);

        reports.KeptBefore.Should().Be(FourDays.From);
        reports.Generations.Should().BeEmpty();
        visits.KeptBefore.Should().Be(FourDays.From);
        visits.Generations.Should().BeEmpty();
    }

    /// <summary>
    /// A stretch kept to its last day is read from kept rows to its end, whatever the day after it — and the
    /// reports of its first day are read from the two days before as well, which their visits can have begun on.
    /// </summary>
    [Fact]
    public void A_Stretch_Kept_Whole_Is_Read_From_Kept_Rows_To_Its_End()
    {
        var coverage = Kept(FirstReport, 1, 2, 3, 4, 5, 6, 7);

        var reports = coverage.ForReports(FourDays);
        var visits = coverage.ForVisits(FourDays);

        reports.KeptBefore.Should().Be(FourDays.To);
        DaysOf(reports).Should().Equal(2, 3, 4, 5, 6, 7);
        visits.KeptBefore.Should().Be(FourDays.To);
        DaysOf(visits).Should().Equal(4, 5, 6, 7);
    }

    /// <summary>
    /// A day's visits are kept whole under it, but some of its reports can be kept under the two days before
    /// it, so the reports of a day wait for those days and its visits do not.
    /// </summary>
    [Fact]
    public void Reports_Wait_For_The_Two_Days_Before_And_Visits_Do_Not()
    {
        var coverage = Kept(FirstReport, 4, 5, 6, 7);

        var reports = coverage.ForReports(FourDays);
        var visits = coverage.ForVisits(FourDays);

        reports.KeptBefore.Should().Be(FourDays.From);
        reports.Generations.Should().BeEmpty();
        visits.KeptBefore.Should().Be(FourDays.To);
        DaysOf(visits).Should().Equal(4, 5, 6, 7);
    }

    /// <summary>
    /// A day before the oldest report the website holds has nothing to keep, so nothing is waited for.
    /// </summary>
    [Fact]
    public void A_Day_Before_The_Oldest_Report_Has_Nothing_To_Wait_For()
    {
        var reading = Kept(May(4), 4, 5, 6, 7).ForReports(FourDays);

        reading.KeptBefore.Should().Be(FourDays.To);
        DaysOf(reading).Should().Equal(4, 5, 6, 7);
    }

    /// <summary>
    /// The first day that cannot be read from kept rows is where the stretch is counted from its reports, to
    /// its end: a day kept after it is not read, so no report is ever counted both ways.
    /// </summary>
    [Fact]
    public void The_First_Day_Not_Kept_Is_Where_The_Stretch_Turns_To_Its_Reports()
    {
        var coverage = Kept(FirstReport, 1, 2, 3, 4, 6, 7);

        var reports = coverage.ForReports(FourDays);
        var visits = coverage.ForVisits(FourDays);

        reports.KeptBefore.Should().Be(Midnight(May(5)));
        DaysOf(reports).Should().Equal(2, 3, 4);
        visits.KeptBefore.Should().Be(Midnight(May(5)));
        DaysOf(visits).Should().Equal(4);
    }

    /// <summary>
    /// A stretch beginning part of the way through a day is split at a midnight all the same, and a split
    /// falling at the stretch's first day falls before the instant it begins at.
    /// </summary>
    [Fact]
    public void A_Stretch_Beginning_Part_Way_Through_A_Day_Is_Split_At_A_Midnight()
    {
        var from = Midnight(May(4)).AddHours(10);
        var range = new TimeRange(from, from.AddDays(2));

        Kept(FirstReport, 4).ForVisits(range).KeptBefore.Should().Be(Midnight(May(5)));
        KeptCoverage.Nothing.ForVisits(range).KeptBefore.Should().Be(Midnight(May(4)));
    }

    /// <summary>
    /// Without the day of the oldest report a day nothing was kept of cannot be told from one before any
    /// report, so nothing is read from kept rows.
    /// </summary>
    [Fact]
    public void Nothing_Is_Read_From_Kept_Rows_Where_The_Oldest_Report_Is_Unknown()
    {
        var reading = Kept(null, 1, 2, 3, 4, 5, 6, 7).ForVisits(FourDays);

        reading.KeptBefore.Should().Be(FourDays.From);
        reading.Generations.Should().BeEmpty();
    }

    [Fact]
    public void A_Stretch_With_Nothing_In_It_Reads_Nothing_Kept()
    {
        var reading = Kept(FirstReport, 1, 2, 3, 4, 5, 6, 7).ForReports(default);

        reading.Generations.Should().BeEmpty();
    }

    /// <summary>
    /// A reading binds where kept rows stop being read as milliseconds, and each day read beside its
    /// generation, in the same order, as the text the statement turns back into each.
    /// </summary>
    [Fact]
    public void A_Reading_Binds_Where_Kept_Rows_End_And_Each_Day_Beside_Its_Generation()
    {
        var bound = Kept(FirstReport, 1, 2, 3, 4, 5, 6, 7).ForVisits(FourDays).Parameters()
            .ToDictionary(parameter => parameter.Name, parameter => parameter.Value);

        bound.Keys.Should().BeEquivalentTo("kept_before_ms", "kept_days", "kept_generations");
        bound["kept_before_ms"].Should().Be(FourDays.To.ToUnixTimeMilliseconds());
        ((string[])bound["kept_days"]).Should().Equal("2026-05-04", "2026-05-05", "2026-05-06", "2026-05-07");
        ((string[])bound["kept_generations"]).Should().Equal(
            "019b2a4e-2a00-7000-8000-000000000004",
            "019b2a4e-2a00-7000-8000-000000000005",
            "019b2a4e-2a00-7000-8000-000000000006",
            "019b2a4e-2a00-7000-8000-000000000007");
    }

    [Fact]
    public void Coverage_Refuses_Missing_Generations()
    {
        var create = () => new KeptCoverage(null!, FirstReport);

        create.Should().Throw<ArgumentNullException>();
    }

    private static DateOnly May(int day) => new(2026, 5, day);

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    /// <summary>A generation for a day of May, told apart by the day in its last byte.</summary>
    private static Guid Generation(int day) => new(0x019b2a4e, 0x2a00, 0x7000, 0x80, 0, 0, 0, 0, 0, 0, (byte)day);

    private static KeptCoverage Kept(DateOnly? firstReport, params int[] days) =>
        new(days.ToDictionary(May, Generation), firstReport);

    private static int[] DaysOf(KeptReading reading) => [.. reading.Generations.Select(kept => kept.Day.Day)];
}
