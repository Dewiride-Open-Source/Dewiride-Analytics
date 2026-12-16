namespace Dewiride.Analytics.Application.Tenancy;

/// <summary>
/// Resolves the authorisation scope for a telemetry request.
/// </summary>
/// <remarks>
/// Two implementations exist and they are the single point at which the two editions differ
/// on tenancy. The Community implementation resolves against the one organisation that
/// exists in a self-hosted install; the commercial implementation resolves the caller's
/// membership across organisations. Everything downstream — every query, every screen — is
/// written once against the resulting <see cref="TenantScope"/>.
/// </remarks>
public interface ITenantScopeProvider
{
    /// <summary>
    /// Resolves the scope for the current caller against a site.
    /// </summary>
    /// <param name="siteId">The site being requested.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The scope, or <see langword="null"/> when the site does not exist or the caller has no
    /// role on it. Callers must treat both cases identically and respond as though the site
    /// does not exist, so that the API cannot be used to test which site identifiers are real.
    /// </returns>
    Task<TenantScope?> ResolveAsync(Guid siteId, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the scope a named person holds on a site, for work done on their behalf while they
    /// are not making a request.
    /// </summary>
    /// <remarks>
    /// The same question as <see cref="ResolveAsync"/>, asked about somebody the engine has chosen
    /// rather than whoever is signed in: a summary written to a person reads only what that person
    /// could open on a screen at the moment it is written, and the scope is the proof of it. The
    /// person is never taken from a request; nothing a caller sends may decide whose access is
    /// checked.
    /// </remarks>
    /// <param name="userId">The person the work is done for.</param>
    /// <param name="siteId">The site being read.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The scope, or <see langword="null"/> when the site does not exist, belongs to a closed
    /// account, or the person has no role on it — the same three answers, given identically.
    /// </returns>
    Task<TenantScope?> ResolveForAsync(Guid userId, Guid siteId, CancellationToken cancellationToken);
}
