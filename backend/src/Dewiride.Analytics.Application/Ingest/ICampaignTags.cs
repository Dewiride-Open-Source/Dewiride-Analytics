using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Application.Ingest;

/// <summary>
/// Reads which advert or tagged link a page view was opened from, out of the address it was opened
/// at.
/// </summary>
/// <remarks>
/// <para>
/// The address's query is not kept unless the site is set to keep query strings, which none is by
/// default — it can carry anything, a search or somebody's address among it — so whatever a report
/// needs from it has to be read out as the page view arrives, or it is gone. This is that reading,
/// for campaigns, and it keeps the names a campaign report counts by and nothing else from the
/// query.
/// </para>
/// <para>
/// Asked of page views alone: every other report is an account of a page already arrived at. The
/// address is read as the report names it. The tracker in the visitor's browser names it as the
/// visitor opened it; so does the no-script image of the snippet a site's owner pastes, whose page
/// is the address the browser says the image was requested from; and so does a site's own server
/// reporter that sends the address whole. The WordPress plugin's reports from the site's own server,
/// and the image it shows a browser running no script, name the page without its query,
/// deliberately, so a visit nothing but those saw is counted under no campaign. A visitor whose
/// browser runs the plugin's tracker is counted under theirs all the same.
/// </para>
/// <para>
/// The open-source edition reads none, and every page view it stores names no campaign: the report
/// these names are counted for is part of the hosted service. The schema is the same in both, so
/// the columns are there and empty.
/// </para>
/// <para>
/// Asked on the busiest path in the product, so an implementation reads the address it is handed
/// and nothing else.
/// </para>
/// </remarks>
public interface ICampaignTags
{
    /// <summary>
    /// The campaign an address names.
    /// </summary>
    /// <param name="page">The address a page view was opened at, as its report names it.</param>
    /// <returns>The campaign, or <see langword="null"/> where the address names none.</returns>
    Campaign? NamedBy(Uri page);
}
