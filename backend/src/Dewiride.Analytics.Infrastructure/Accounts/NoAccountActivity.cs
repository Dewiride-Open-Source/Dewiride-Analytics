using Dewiride.Analytics.Application.Accounts;

namespace Dewiride.Analytics.Infrastructure.Accounts;

/// <summary>
/// Keeps nothing about when anybody used the dashboard.
/// </summary>
/// <remarks>
/// The open-source edition's answer, and a real one rather than a stand-in: nothing on an
/// installation somebody runs themselves shows when each person last used it, and a moment kept
/// for a page nobody can open is a moment kept for nothing.
/// </remarks>
public sealed class NoAccountActivity : IAccountActivity
{
    /// <inheritdoc />
    public Task NoteAsync(Guid userId, CancellationToken cancellationToken) => Task.CompletedTask;
}
