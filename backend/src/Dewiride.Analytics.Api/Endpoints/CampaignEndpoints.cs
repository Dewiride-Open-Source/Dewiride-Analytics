using Dewiride.Analytics.Api.Analytics;
using Dewiride.Analytics.Api.Contracts;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Tenancy;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using static Dewiride.Analytics.Api.Analytics.QueryVocabulary;

namespace Dewiride.Analytics.Api.Endpoints;

/// <summary>
/// The campaigns a website's visits arrived from, and what each campaign's visits were concluded to
/// be.
/// </summary>
/// <remarks>
/// <para>
/// Answered from what every page view was stored with, so it is as much as the edition running it
/// reads: the hosted service reads which campaign a page view's address named, and an installation
/// that reads none answers that no visit named one. The statement, the schema and this answer are
/// the same in both, which is what keeps the two editions one product.
/// </para>
/// <para>
/// On the same terms as every other read of a website's numbers: the period is checked before the
/// website is resolved, and a website that does not exist and one the caller has no role on are
/// answered identically. A campaign's names are whatever the link they arrived from said, so they
/// travel in the answer as values and are never logged.
/// </para>
/// </remarks>
internal static class CampaignEndpoints
{
    /// <summary>
    /// Maps the question about a website's campaigns.
    /// </summary>
    /// <param name="routes">The route builder.</param>
    public static void MapCampaigns(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/api/sites/{siteId:guid}/campaigns", CampaignsAsync)
            .WithName("SiteCampaigns")
            .WithSummary("Returns the campaigns a period's visits arrived from, and what those visits were.");
    }

    /// <summary>
    /// Answers with the busiest campaigns of a period.
    /// </summary>
    /// <remarks>
    /// Answering rebuilds the period's visits from the activity behind them, on the same terms as the
    /// details a list of visits can be narrowed by.
    /// </remarks>
    private static async Task<Results<Ok<CampaignsResponse>, NotFound, ProblemHttpResult>> CampaignsAsync(
        [AsParameters] JudgedParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        IOptions<ClassificationOptions> classification,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!RequestedWindow.TryResolve(
                parameters.From,
                parameters.To,
                RequestedWindow.Longest,
                clock,
                out var range,
                out var refusal))
        {
            return Unusable(refusal);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var held = await telemetry
            .GetSiteCampaignsAsync(
                scope,
                new SiteCampaignsQuery(range, classification.Value.IdleTimeout, SiteCampaignsQuery.MostCampaigns),
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new CampaignsResponse(
                range.From,
                range.To,
                [.. held.Campaigns.Select(Reported)],
                Reported(held.Unattributed)));
    }

    /// <summary>Reports one campaign as the wire spells it.</summary>
    /// <param name="campaign">The campaign and its visits.</param>
    /// <returns>The row.</returns>
    private static CampaignRow Reported(CampaignVisits campaign) =>
        new(
            campaign.Campaign.Source,
            campaign.Campaign.Medium,
            campaign.Campaign.Name,
            campaign.Campaign.Network is { } network ? ReportedNames.AdNetworks[network] : null,
            campaign.Verdicts.Sum(verdict => verdict.Visits),
            Reported(campaign.Verdicts));

    /// <summary>Reports visits by conclusion as the wire spells them, in the order they were counted.</summary>
    /// <param name="verdicts">The visits, one entry per conclusion.</param>
    /// <returns>The entries.</returns>
    private static CampaignVerdict[] Reported(IEnumerable<CategoryVisits> verdicts) =>
        [.. verdicts.Select(verdict =>
            new CampaignVerdict(ReportedNames.Categories[verdict.Category], verdict.Visits))];
}
