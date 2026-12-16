using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClickHouse.Driver;
using ClickHouse.Driver.ADO.Parameters;
using ClickHouse.Driver.ADO.Readers;
using ClickHouse.Driver.Utility;
using Dewiride.Analytics.Application.Keeping;
using Dewiride.Analytics.Application.Telemetry;

namespace Dewiride.Analytics.Infrastructure.ClickHouse.Analytics;

/// <summary>
/// Works out a website's reports a UTC day at a time in the telemetry store, and keeps them there
/// beside the record of each day kept.
/// </summary>
/// <remarks>
/// <para>
/// The rows and the records of the days they were kept under are held in the same store, so that
/// restoring the store from a backup restores both as one: a record naming a generation whose rows were
/// never restored would be read as a quiet day.
/// </para>
/// <para>
/// A working-out writes its rows first and its records after them, so a reader that finds a record finds
/// every row it names. Its generation is minted as it begins, from the clock, so how long ago one began
/// can be read from the generation itself.
/// </para>
/// </remarks>
/// <param name="client">Telemetry store client.</param>
/// <param name="clock">The present moment.</param>
internal sealed class ClickHouseActivityKeeper(IClickHouseClient client, TimeProvider clock) : IActivityKeeper
{
    /// <summary>The columns of a day's record, in the order <see cref="Recorded"/> writes values for them.</summary>
    private static readonly string[] RecordColumns =
    [
        "site_id",
        "day",
        "generation",
        "fingerprint",
        "reports",
        "checksum",
        "kept_at",
    ];

    private readonly ConcurrentDictionary<TimeSpan, string> fingerprints = new();

    /// <inheritdoc />
    /// <remarks>
    /// The SHA-256 of the two statements a day is worked out and tallied by, and of the two lengths they
    /// are bound with, so that a build which changes either statement, or an installation whose idle
    /// timeout changes, works every day out again rather than reading days worked out another way.
    /// </remarks>
    public string FingerprintFor(TimeSpan idleTimeout) =>
        fingerprints.GetOrAdd(idleTimeout, Fingerprint);

    /// <inheritdoc />
    public async Task<DateOnly?> FirstReportDayAsync(Guid siteId, CancellationToken cancellationToken)
    {
        await using var reader = await ExecuteAsync(KeepingSqlCompiler.CompileFirstReport(siteId), cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? KeptRows.DayOrNothing(reader, 0)
            : null;
    }

    /// <inheritdoc />
    public async Task<ImmutableArray<KeptDay>> ReadKeptAsync(Guid siteId, CancellationToken cancellationToken)
    {
        var days = ImmutableArray.CreateBuilder<KeptDay>();

        await using var reader = await ExecuteAsync(KeepingSqlCompiler.CompileKeptDays(siteId), cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            days.Add(new KeptDay(
                KeptRows.Day(reader, 0),
                reader.GetGuid(1),
                reader.GetString(2),
                new DayTally(reader.GetUInt64(3), reader.GetUInt64(4)),
                reader.GetDateTimeOffset(5)));
        }

        return days.DrainToImmutable();
    }

    /// <inheritdoc />
    public async Task<ImmutableArray<SurveyedDay>> SurveyAsync(
        Guid siteId,
        DateOnly first,
        DateOnly last,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken)
    {
        var days = ImmutableArray.CreateBuilder<SurveyedDay>();

        await using var reader = await ExecuteAsync(
                KeepingSqlCompiler.CompileTally(siteId, first, last, idleTimeout),
                cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            days.Add(new SurveyedDay(
                KeptRows.Day(reader, 0),
                new DayTally(reader.GetUInt64(1), reader.GetUInt64(2))));
        }

        return days.DrainToImmutable();
    }

    /// <inheritdoc />
    public async Task KeepAsync(DayStretch stretch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stretch);

        var generation = Guid.CreateVersion7(clock.GetUtcNow());

        await ExecuteNonQueryAsync(KeepingSqlCompiler.CompileKeep(stretch, generation), cancellationToken)
            .ConfigureAwait(false);
        await client.InsertBinaryAsync(
                KeepingSqlCompiler.DaysTable,
                RecordColumns,
                Recorded(stretch, generation, FingerprintFor(stretch.IdleTimeout), clock.GetUtcNow()),
                ClickHouseMonthConsolidation.Waited(),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImmutableArray<KeptGeneration>> ListGenerationsAsync(Guid siteId, CancellationToken cancellationToken)
    {
        var generations = ImmutableArray.CreateBuilder<KeptGeneration>();

        await using var reader = await ExecuteAsync(KeepingSqlCompiler.CompileGenerations(siteId), cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            generations.Add(new KeptGeneration(KeptRows.Day(reader, 0), reader.GetGuid(1)));
        }

        return generations.DrainToImmutable();
    }

    /// <inheritdoc />
    public Task ClearAsync(Guid siteId, ImmutableArray<KeptGeneration> generations, CancellationToken cancellationToken) =>
        generations.IsEmpty
            ? Task.CompletedTask
            : ExecuteNonQueryAsync(KeepingSqlCompiler.CompileClear(siteId, generations), cancellationToken);

    private static string Fingerprint(TimeSpan idleTimeout)
    {
        var described = string.Join(
            '\n',
            KeepingSqlCompiler.KeepingStatement,
            KeepingSqlCompiler.TallyStatement,
            Seconds(idleTimeout),
            Seconds(VisitorKeys.LongestVisit));

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(described)));
    }

    private static string Seconds(TimeSpan span) => ((long)span.TotalSeconds).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// One record per day of a stretch, each with the tally of the reports its own working-out reads.
    /// </summary>
    private static IEnumerable<object[]> Recorded(DayStretch stretch, Guid generation, string fingerprint, DateTimeOffset keptAt)
    {
        for (var day = stretch.First; day <= stretch.Last; day = day.AddDays(1))
        {
            var tally = stretch.Tallies.GetValueOrDefault(day);

            yield return
            [
                stretch.SiteId,
                day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                generation,
                fingerprint,
                tally.Reports,
                tally.Checksum,
                keptAt.UtcDateTime,
            ];
        }
    }

    private static ClickHouseParameterCollection Bound(CompiledStatement statement)
    {
        var parameters = new ClickHouseParameterCollection();

        foreach (var parameter in statement.Parameters)
        {
            parameters.AddParameter(parameter.Name, parameter.Value);
        }

        return parameters;
    }

    private async Task<ClickHouseDataReader> ExecuteAsync(CompiledStatement statement, CancellationToken cancellationToken) =>
        await client.ExecuteReaderAsync(statement.Sql, Bound(statement), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

    private Task<int> ExecuteNonQueryAsync(CompiledStatement statement, CancellationToken cancellationToken) =>
        client.ExecuteNonQueryAsync(statement.Sql, Bound(statement), cancellationToken: cancellationToken);
}
