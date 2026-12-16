using System.Collections.Immutable;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;
using Dewiride.Analytics.Testing;

namespace Dewiride.Analytics.SqlTests;

/// <summary>
/// Approves the statements that keep a website's reports worked out, a UTC day at a time.
/// </summary>
/// <remarks>
/// A kept day is read in place of its reports, so a change to how one is worked out is a change to every
/// figure a screen counts from it. The approved statements make the change visible, and the fingerprint
/// every kept day is recorded with — taken from the same text — makes sure days worked out by the old
/// statement are read from their reports until they have been worked out by the new one.
/// </remarks>
public sealed class KeepingSqlCompilerTests
{
    private static readonly Guid SiteId = Guid.Parse("0197c0de-0000-7000-8000-000000000001");

    /// <summary>A generation, as a working-out mints one.</summary>
    private static readonly Guid Generation = Guid.Parse("019b2a4e-2a00-7000-8000-00000000000a");

    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    /// <summary>A fingerprint, as the running build takes one.</summary>
    private const string Fingerprint = "fingerprint-of-the-running-build";

    /// <summary>The first week of May 2026.</summary>
    private static readonly DayStretch FirstWeekOfMay = new(
        SiteId,
        new DateOnly(2026, 5, 1),
        new DateOnly(2026, 5, 7),
        IdleTimeout,
        ImmutableDictionary<DateOnly, DayTally>.Empty);

    [Fact]
    public void First_Report()
    {
        Snapshot.Matches(CompiledStatementReport.Render(KeepingSqlCompiler.CompileFirstReport(SiteId)));
    }

    [Fact]
    public void Kept_Days()
    {
        Snapshot.Matches(CompiledStatementReport.Render(KeepingSqlCompiler.CompileKeptDays(SiteId)));
    }

    [Fact]
    public void Day_Tallies()
    {
        var statement = KeepingSqlCompiler.CompileTally(SiteId, FirstWeekOfMay.First, FirstWeekOfMay.Last, IdleTimeout);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    [Fact]
    public void Keep_Days()
    {
        Snapshot.Matches(CompiledStatementReport.Render(KeepingSqlCompiler.CompileKeep(FirstWeekOfMay, Generation)));
    }

    [Fact]
    public void Kept_Coverage()
    {
        var firstWeek = new TimeRange(Midnight(FirstWeekOfMay.First), Midnight(FirstWeekOfMay.Last.AddDays(1)));

        Snapshot.Matches(CompiledStatementReport.Render(KeepingSqlCompiler.CompileCoverage(SiteId, firstWeek, Fingerprint)));
    }

    [Fact]
    public void Kept_Generations()
    {
        Snapshot.Matches(CompiledStatementReport.Render(KeepingSqlCompiler.CompileGenerations(SiteId)));
    }

    [Fact]
    public void Clear_Generations()
    {
        var statement = KeepingSqlCompiler.CompileClear(
            SiteId,
            [
                new KeptGeneration(new DateOnly(2026, 5, 1), Generation),
                new KeptGeneration(new DateOnly(2026, 5, 2), Generation),
            ]);

        Snapshot.Matches(CompiledStatementReport.Render(statement));
    }

    /// <summary>
    /// A screen reads a kept day only where its record carries the running build's fingerprint, so one way
    /// of working a day out has one fingerprint, and another way another.
    /// </summary>
    [Fact]
    public void A_Fingerprint_Names_One_Way_Of_Working_A_Day_Out()
    {
        var fingerprint = KeepingSqlCompiler.Fingerprint(IdleTimeout);

        fingerprint.Should().MatchRegex("^[0-9a-f]{64}$");
        KeepingSqlCompiler.Fingerprint(TimeSpan.FromMinutes(30)).Should().Be(fingerprint);
        KeepingSqlCompiler.Fingerprint(TimeSpan.FromMinutes(45)).Should().NotBe(fingerprint);
    }

    /// <summary>
    /// A day's tally hashes every column its working-out reads, so a correction to any of them is noticed,
    /// and its working-out keeps every one of them but the identifier identity is settled by.
    /// </summary>
    [Fact]
    public void A_Tally_Hashes_Every_Column_A_Working_Out_Reads()
    {
        var tally = KeepingSqlCompiler.CompileTally(SiteId, FirstWeekOfMay.First, FirstWeekOfMay.Last, IdleTimeout).Sql;
        var kept = KeepingSqlCompiler.Kept.Select(column => column.Column).ToArray();

        tally.Should().Contain($"cityHash64(({string.Join(", ", KeepingSqlCompiler.Read)}))");
        KeepingSqlCompiler.Read.Except(kept).Should().Equal("correlation_id");
        kept.Should().NotContain("ip_address").And.NotContain("user_agent");
    }

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
