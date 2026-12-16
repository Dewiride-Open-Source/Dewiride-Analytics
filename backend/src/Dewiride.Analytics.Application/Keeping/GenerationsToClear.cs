using System.Collections.Immutable;

namespace Dewiride.Analytics.Application.Keeping;

/// <summary>
/// Decides which kept rows no reader will take again.
/// </summary>
/// <remarks>
/// <para>
/// A day's rows are read only from the generation its newest record names, so the rows of any other
/// generation of that day are read by nobody who reads the record afterwards. They are left for
/// <see cref="Grace"/> after the record that replaced them was written, because a question that read the
/// older record just before may still be reading them.
/// </para>
/// <para>
/// A generation no record names is a working-out that stopped before it recorded what it kept, or one
/// still under way. It is left for <see cref="Grace"/> after it began, which is longer than any
/// working-out is allowed to run.
/// </para>
/// </remarks>
public static class GenerationsToClear
{
    /// <summary>
    /// How long rows nobody will read again are left before they are deleted.
    /// </summary>
    /// <remarks>
    /// Longer than any question a screen asks may run, and than a working-out may run, several times
    /// over.
    /// </remarks>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Chooses the days and generations whose rows go.
    /// </summary>
    /// <param name="kept">The newest record of each day kept for a website.</param>
    /// <param name="present">Each day and generation its kept rows were written under.</param>
    /// <param name="now">The present moment.</param>
    /// <returns>The days and generations whose rows go.</returns>
    public static ImmutableArray<KeptGeneration> Choose(
        IReadOnlyDictionary<DateOnly, KeptDay> kept,
        ImmutableArray<KeptGeneration> present,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(kept);

        var before = now - Grace;

        return [.. present.Where(rows => Cleared(rows, kept.GetValueOrDefault(rows.Day), before))];
    }

    /// <summary>
    /// When a generation began: the instant its identifier was minted at.
    /// </summary>
    /// <remarks>
    /// A generation is a version 7 identifier, whose first six bytes are the milliseconds since the Unix
    /// epoch, most significant first.
    /// </remarks>
    /// <param name="generation">The generation.</param>
    /// <returns>The instant.</returns>
    public static DateTimeOffset BeganAt(Guid generation)
    {
        Span<byte> bytes = stackalloc byte[16];
        generation.TryWriteBytes(bytes, bigEndian: true, out _);

        var milliseconds = 0L;

        for (var at = 0; at < 6; at++)
        {
            milliseconds = (milliseconds << 8) | bytes[at];
        }

        return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
    }

    private static bool Cleared(KeptGeneration rows, KeptDay? record, DateTimeOffset before) =>
        record?.Generation != rows.Generation
        && BeganAt(rows.Generation) <= before
        && (record is null || record.KeptAt <= before);
}
