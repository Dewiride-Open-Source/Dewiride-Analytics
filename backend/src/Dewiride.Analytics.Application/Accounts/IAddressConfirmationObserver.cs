namespace Dewiride.Analytics.Application.Accounts;

/// <summary>
/// Something that follows from somebody proving, for the first time, that they hold the address
/// on their account.
/// </summary>
/// <remarks>
/// <para>
/// An address is proved by the link sent when an account is created, or by a completed password
/// reset, which proves the same thing. The free product needs nothing more to happen when either
/// does; what an edition adds here is whatever has no meaning on a server somebody runs themselves
/// — a welcome to a trial, say. Any number may be registered, including none, and none is the
/// ordinary outcome.
/// </para>
/// <para>
/// Told once, when the address goes from unproved to proved, and after that has been saved. An
/// observer must not throw for any reason but cancellation: the confirmation is the answer the
/// person is given, and nothing that follows from it is allowed to change that answer.
/// </para>
/// </remarks>
public interface IAddressConfirmationObserver
{
    /// <summary>The address on an account has just been proved for the first time.</summary>
    /// <param name="userId">The account.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task ConfirmedAsync(Guid userId, CancellationToken cancellationToken);
}
