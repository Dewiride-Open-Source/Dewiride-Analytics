using System.Collections.Concurrent;
using Dewiride.Analytics.Application.Accounts;

namespace Dewiride.Analytics.Integration.Tests.Fixtures;

/// <summary>
/// Remembers everybody the engine noted as opening the dashboard, in the order it noted them.
/// </summary>
/// <remarks>
/// Put in place of the edition's own for one host, so a test can see who the engine told it about
/// without an edition that keeps anything.
/// </remarks>
internal sealed class NotedActivity : IAccountActivity
{
    private readonly ConcurrentQueue<Guid> noted = new();

    /// <summary>Everybody noted since the last <see cref="Clear"/>, oldest first.</summary>
    public IReadOnlyList<Guid> People => [.. noted];

    /// <summary>Forgets everybody noted so far.</summary>
    public void Clear() => noted.Clear();

    /// <inheritdoc />
    public Task NoteAsync(Guid userId, CancellationToken cancellationToken)
    {
        noted.Enqueue(userId);

        return Task.CompletedTask;
    }
}
