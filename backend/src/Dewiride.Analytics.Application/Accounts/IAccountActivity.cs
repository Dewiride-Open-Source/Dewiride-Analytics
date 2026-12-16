namespace Dewiride.Analytics.Application.Accounts;

/// <summary>
/// Notes that somebody signed in has opened the dashboard.
/// </summary>
/// <remarks>
/// <para>
/// Told by the read of who is signed in, which the dashboard makes whenever it is opened, for
/// whoever it finds signed in. What an edition keeps is therefore when each person last opened the
/// product rather than when they last typed a password: a sign-in lasts a fortnight, and somebody
/// who opens the dashboard every morning would otherwise look gone. A dashboard left open and used
/// without being opened again is not told about again, so it is the opening that is noted, not
/// every minute spent in it. The free product keeps nothing; what an edition adds here is whatever
/// has no meaning on a server somebody runs themselves — telling whoever runs a hosted service
/// which of its accounts are being used, say.
/// </para>
/// <para>
/// An implementation must not throw for any reason but cancellation. The read it is told from is
/// the answer every screen waits for, and noting that somebody arrived is not allowed to change
/// it.
/// </para>
/// </remarks>
public interface IAccountActivity
{
    /// <summary>The person signed in has just opened the dashboard.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once the opening has been noted, or passed over.</returns>
    Task NoteAsync(Guid userId, CancellationToken cancellationToken);
}
