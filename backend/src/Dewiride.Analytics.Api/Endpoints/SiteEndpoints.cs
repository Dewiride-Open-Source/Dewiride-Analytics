using System.Collections.Frozen;
using System.Collections.Immutable;
using Dewiride.Analytics.Api.Analytics;
using Dewiride.Analytics.Api.Contracts;
using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Sessions;
using Dewiride.Analytics.Application.Sites;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Extensibility;
using Dewiride.Analytics.Infrastructure.Tenancy;
using static Dewiride.Analytics.Api.Analytics.QueryVocabulary;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Dewiride.Analytics.Api.Endpoints;

/// <summary>
/// Reading a site's numbers, and keeping the list of sites they belong to.
/// </summary>
/// <remarks>
/// <para>
/// Every one of these begins by asking for a <see cref="TenantScope"/>, which can only be
/// obtained by having a role on the site being read. Nothing here trusts the identifier in the
/// path: a site identifier is printed in the page source of every page it measures, so it
/// identifies a site and grants nothing.
/// </para>
/// <para>
/// A site that does not exist and a site the caller has no role on are answered identically, so
/// the endpoint cannot be used to discover which identifiers on an install are real.
/// </para>
/// </remarks>
internal static class SiteEndpoints
{
    /// <summary>
    /// Visits returned when the caller does not say how many they want. Enough to fill a screen
    /// and read down, and small enough that the evidence on each one still arrives quickly.
    /// </summary>
    private const int DefaultVisits = 50;

    /// <summary>
    /// Pages returned when the caller does not say how many they want. A list somebody reads down
    /// in one glance to see where a period's attention went, rather than a site map.
    /// </summary>
    private const int DefaultPages = 10;

    /// <summary>Places returned when the caller does not say how many they want.</summary>
    private const int DefaultPlaces = 10;

    /// <summary>
    /// How a place list is grouped when the caller does not say.
    /// </summary>
    /// <remarks>
    /// Countries. They are the reliable half of the answer, and the one a reader can hold in
    /// their head — a site with traffic from thirty countries has traffic from several hundred
    /// towns.
    /// </remarks>
    private const string DefaultGrouping = "country";

    /// <summary>Sources returned when the caller does not say how many they want.</summary>
    private const int DefaultSources = 10;

    /// <summary>
    /// How a source list is grouped when the caller does not say.
    /// </summary>
    /// <remarks>
    /// By kind. It is five rows that answer the question outright — how much of an audience search
    /// brings, and how much arrives by nothing that named itself — where a list of hostnames
    /// answers it only for a reader who already knows which of the names are search engines and is
    /// willing to add them up.
    /// </remarks>
    private const string DefaultSourceGrouping = "kind";

    /// <summary>Software names returned when the caller does not say how many they want.</summary>
    private const int DefaultNames = 10;

    /// <summary>
    /// How a software list is grouped when the caller does not say.
    /// </summary>
    /// <remarks>
    /// Browsers. They are the half of the answer that changes what somebody would do about it —
    /// an operating system is rarely something a site is built or tested against on its own.
    /// </remarks>
    private const string DefaultSoftwareGrouping = "browser";

    /// <summary>Controls returned when the caller does not say how many.</summary>
    private const int DefaultControls = 10;

    /// <summary>
    /// How a list of presses is gathered when the caller does not say.
    /// </summary>
    /// <remarks>
    /// By the control. What was pressed is the question; where the presses led is a narrower one
    /// that only has an answer on a site that links off itself.
    /// </remarks>
    private const string DefaultActionGrouping = "control";

    /// <summary>Pages returned from the reading list when the caller does not say how many.</summary>
    private const int DefaultReadPages = 10;

    /// <summary>
    /// What a reading list is ordered by when the caller does not say.
    /// </summary>
    /// <remarks>
    /// Attention. It is the figure somebody came to the question for, and the one a page can be
    /// improved against — how far down a page a reader got is a property of how long the page is
    /// as much as of what it was worth.
    /// </remarks>
    private const string DefaultRanking = "attention";

    /// <summary>Pages returned from an arrival or departure list when the caller does not say how many.</summary>
    private const int DefaultVisitPages = 10;

    /// <summary>
    /// Which end of a visit is counted when the caller does not say.
    /// </summary>
    /// <remarks>
    /// Where visits began. It is the half somebody can act on — a page people arrive at is a page
    /// worth writing more of — while where they left is mostly a description of where a site ends.
    /// </remarks>
    private const string DefaultPosition = "entry";

    /// <summary>What is said when a list is narrowed to a conclusion this product never reaches.</summary>
    private const string UnreachedCategory =
        "Narrow to the conclusions this product reaches, or leave it out for all of them.";

    /// <summary>What is said when a list is narrowed to a kind of device this product never reports.</summary>
    private const string UnreachedDevice =
        "Narrow to the kinds of device this product reports, or leave it out for all of them.";

    /// <summary>What is said when a list is narrowed to a kind of source this product never reports.</summary>
    private const string UnreachedSourceKind =
        "Narrow to the kinds of source this product reports, or leave it out for all of them.";

    /// <summary>
    /// What each role is called on the wire.
    /// </summary>
    /// <remarks>
    /// Written out rather than derived from the enumeration, so that renaming a member in C#
    /// cannot silently change a published wire format the dashboard reads.
    /// </remarks>
    private static readonly FrozenDictionary<SiteRole, string> RoleNames =
        new Dictionary<SiteRole, string>
        {
            [SiteRole.Viewer] = "viewer",
            [SiteRole.Editor] = "editor",
            [SiteRole.Owner] = "owner",
        }.ToFrozenDictionary();

    /// <summary>
    /// What a place list may be grouped by, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out rather than derived from the enumeration, so renaming a member in C# cannot
    /// change an address the dashboard already asks for. Anything not in this table is refused
    /// before it reaches the compiler, which is a second answer to the same question the compiler
    /// already settles by taking its column from a fixed table of its own.
    /// </remarks>
    private static readonly FrozenDictionary<string, LocationGrouping> Groupings =
        new Dictionary<string, LocationGrouping>(StringComparer.OrdinalIgnoreCase)
        {
            ["country"] = LocationGrouping.Country,
            ["town"] = LocationGrouping.Town,
            ["network"] = LocationGrouping.Network,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<LocationGrouping, string> GroupingNames =
        Groupings.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// What a source list may be grouped by, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out for the same reason the place groupings are, and refused here before the
    /// compiler is reached for the same reason.
    /// </remarks>
    private static readonly FrozenDictionary<string, SourceGrouping> SourceGroupings =
        new Dictionary<string, SourceGrouping>(StringComparer.OrdinalIgnoreCase)
        {
            ["kind"] = SourceGrouping.Kind,
            ["site"] = SourceGrouping.Site,
            ["address"] = SourceGrouping.Address,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<SourceGrouping, string> SourceGroupingNames =
        SourceGroupings.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// What a software list may be grouped by, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out for the same reason the place groupings are, and refused here before the
    /// compiler is reached for the same reason.
    /// </remarks>
    private static readonly FrozenDictionary<string, SoftwareGrouping> SoftwareGroupings =
        new Dictionary<string, SoftwareGrouping>(StringComparer.OrdinalIgnoreCase)
        {
            ["browser"] = SoftwareGrouping.Browser,
            ["system"] = SoftwareGrouping.OperatingSystem,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<SoftwareGrouping, string> SoftwareGroupingNames =
        SoftwareGroupings.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// How a list of presses may be gathered, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out for the same reason the place groupings are, and refused here before the
    /// compiler is reached for the same reason.
    /// </remarks>
    private static readonly FrozenDictionary<string, ActionGrouping> ActionGroupings =
        new Dictionary<string, ActionGrouping>(StringComparer.OrdinalIgnoreCase)
        {
            ["control"] = ActionGrouping.Control,
            ["destination"] = ActionGrouping.Destination,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<ActionGrouping, string> ActionGroupingNames =
        ActionGroupings.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// What a reading list may be ordered by, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out for the same reason the place groupings are, and refused here before the
    /// compiler is reached for the same reason.
    /// </remarks>
    private static readonly FrozenDictionary<string, EngagementRanking> Rankings =
        new Dictionary<string, EngagementRanking>(StringComparer.OrdinalIgnoreCase)
        {
            ["attention"] = EngagementRanking.Attention,
            ["depth"] = EngagementRanking.Depth,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<EngagementRanking, string> RankingNames =
        Rankings.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// Which end of a visit an arrival list may count, by the word used on the wire.
    /// </summary>
    /// <remarks>
    /// Written out for the same reason the place groupings are, and refused here before the
    /// compiler is reached for the same reason.
    /// </remarks>
    private static readonly FrozenDictionary<string, VisitPosition> Positions =
        new Dictionary<string, VisitPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["entry"] = VisitPosition.Entry,
            ["exit"] = VisitPosition.Exit,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<VisitPosition, string> PositionNames =
        Positions.ToFrozenDictionary(entry => entry.Value, entry => entry.Key);

    /// <summary>
    /// Maps the site listing and the two questions the first screen asks.
    /// </summary>
    /// <param name="routes">The route builder.</param>
    public static void MapSites(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/api/sites", ListAsync)
            .WithName("ListSites")
            .WithSummary("Lists the websites the signed-in person may look at.");

        routes.MapPost("/api/sites", AddAsync)
            .WithName("AddSite")
            .WithSummary("Adds a website to measure, owned by whoever added it.")
            .WithDescription(
                "The new website joins the organisation the caller already owns a website in, so "
                + "somebody who owns none cannot add one.")
            .RequireProofOfOrigin();

        routes.MapDelete("/api/sites/{siteId:guid}", RemoveAsync)
            .WithName("RemoveSite")
            .WithSummary("Removes a website and everything measured for it.")
            .WithDescription(
                "Only the website's owner may remove it, and the last website somebody owns is "
                + "kept, so that they are always able to add another. What was measured for it "
                + "is deleted outright and cannot be brought back.")
            .RequireProofOfOrigin();

        routes.MapGet("/api/sites/{siteId:guid}/overview", OverviewAsync)
            .WithName("SiteOverview")
            .WithSummary("Returns headline totals for a website over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/series", SeriesAsync)
            .WithName("SiteSeries")
            .WithSummary("Returns one measure counted in buckets across a period.");

        routes.MapGet("/api/sites/{siteId:guid}/pages", PagesAsync)
            .WithName("SitePages")
            .WithSummary("Returns the busiest pages on a website over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/actions", ActionsAsync)
            .WithName("SiteActions")
            .WithSummary("Returns what a website's visitors operated over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/locations", LocationsAsync)
            .WithName("SiteLocations")
            .WithSummary("Returns where a website's audience was over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/sources", SourcesAsync)
            .WithName("SiteSources")
            .WithSummary("Returns where a website's visitors came from over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/sources/crawlers", SourceCrawlersAsync)
            .WithName("SiteSourceCrawlers")
            .WithSummary("Returns the crawlers among a website's visitors over a period, by kind and name.");

        routes.MapGet("/api/sites/{siteId:guid}/devices", DevicesAsync)
            .WithName("SiteDevices")
            .WithSummary("Returns what kinds of device a website's audience read on over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/software", SoftwareAsync)
            .WithName("SiteSoftware")
            .WithSummary("Returns the browsers or operating systems a website's audience used over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/engagement", EngagementAsync)
            .WithName("SiteEngagement")
            .WithSummary("Returns how a website's pages were read over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/engagement/pages", PageEngagementAsync)
            .WithName("SitePageEngagement")
            .WithSummary("Returns a website's pages ranked by how they were read over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/traffic", TrafficAsync)
            .WithName("SiteTraffic")
            .WithSummary("Returns judged visits grouped by what generated them.");

        routes.MapGet("/api/sites/{siteId:guid}/traffic/series", TrafficSeriesAsync)
            .WithName("SiteTrafficSeries")
            .WithSummary("Returns judged visits counted by what generated them, bucket by bucket.");

        routes.MapGet("/api/sites/{siteId:guid}/traffic/ai-crawlers", AiCrawlersAsync)
            .WithName("SiteAiCrawlers")
            .WithSummary("Returns the judged visits AI crawlers made, by the company that confirmed each.");

        routes.MapGet("/api/sites/{siteId:guid}/visits", VisitsAsync)
            .WithName("SiteVisits")
            .WithSummary("Returns individual judged visits and the evidence behind each verdict.");

        routes.MapGet("/api/sites/{siteId:guid}/visits/facets", VisitFacetsAsync)
            .WithName("SiteVisitFacets")
            .WithSummary("Returns what each detail of a period's judged visits held, and how many held it.");

        routes.MapGet("/api/sites/{siteId:guid}/visits/totals", VisitTotalsAsync)
            .WithName("SiteVisitTotals")
            .WithSummary("Returns how many visits a website had over a period and how many were a single page.");

        routes.MapGet("/api/sites/{siteId:guid}/visits/pages", VisitPagesAsync)
            .WithName("SiteVisitPages")
            .WithSummary("Returns the pages a website's visits began or ended on over a period.");

        routes.MapGet("/api/sites/{siteId:guid}/visits/{visitKey}/journey", VisitJourneyAsync)
            .WithName("SiteVisitJourney")
            .WithSummary("Returns the pages one visit went through, in order.");

        routes.MapGet("/api/sites/{siteId:guid}/live", LiveAsync)
            .WithName("SiteLive")
            .WithSummary("Returns who has been on a website in the last half hour, and what they are reading.")
            .RequireRateLimiting(RateLimitPolicies.Live);

        routes.MapGet("/api/sites/{siteId:guid}/live/{visitorKey}/trail", LiveTrailAsync)
            .WithName("SiteLiveTrail")
            .WithSummary("Returns the pages one visitor has been on in the last half hour, in order, under the reading their row came from.")
            .RequireRateLimiting(RateLimitPolicies.Live);
    }

    private static async Task<Results<Ok<PagesResponse>, NotFound, ProblemHttpResult>> PagesAsync(
        [AsParameters] PagesParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultPages, SitePagesQuery.MostPages, "pages"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var pages = await telemetry
            .GetSitePagesAsync(
                scope,
                new SitePagesQuery(slice.Range, slice.Limit, slice.Offset) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new PagesResponse(
                slice.Range.From,
                slice.Range.To,
                pages.TotalPageViews,
                pages.TotalPaths,
                pages.MostPageViews,
                [.. pages.Pages.Select(page => new PageRow(page.Path, page.PageViews, page.Visitors))]));
    }

    /// <summary>
    /// Describes the control a step was a press on, where it was one.
    /// </summary>
    /// <param name="press">What was operated, or nothing where the step is an arrival.</param>
    /// <returns>The control, in the vocabulary the dashboard reads.</returns>
    private static VisitPressed? Operated(VisitPress? press) =>
        press is null
            ? null
            : new VisitPressed(
                press.Value.Name,
                ReportedNames.Controls[press.Value.Control],
                press.Value.Target,
                ReportedNames.Targets[press.Value.TargetKind]);

    /// <summary>
    /// Answers what a website's visitors operated.
    /// </summary>
    /// <remarks>
    /// Everything the caller supplied is checked before the site is resolved, so a malformed
    /// request is refused identically whether or not the site exists.
    /// </remarks>
    private static async Task<Results<Ok<ActionsResponse>, NotFound, ProblemHttpResult>> ActionsAsync(
        [AsParameters] ActionsParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!ActionGroupings.TryGetValue(parameters.Grouping ?? DefaultActionGrouping, out var grouping))
        {
            return Unusable("Gather the list by control or by destination.");
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultControls, SiteActionsQuery.MostControls, "controls"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var actions = await telemetry
            .GetSiteActionsAsync(
                scope,
                new SiteActionsQuery(slice.Range, grouping, slice.Limit, slice.Offset) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new ActionsResponse(
                slice.Range.From,
                slice.Range.To,
                ActionGroupingNames[grouping],
                actions.TotalPresses,
                actions.TotalControls,
                actions.MostPresses,
                [
                    .. actions.Controls.Select(control => new ActionRow(
                        control.Name,
                        ReportedNames.Controls[control.Control],
                        control.Presses,
                        control.Visitors)),
                ]));
    }

    /// <summary>
    /// Answers where a website's audience was.
    /// </summary>
    /// <remarks>
    /// Everything the caller supplied is checked before the site is resolved, so a malformed
    /// request is refused identically whether or not the site exists. Checking in the other order
    /// would turn a bad grouping into a way of finding out which identifiers on an install are
    /// real.
    /// </remarks>
    private static async Task<Results<Ok<LocationsResponse>, NotFound, ProblemHttpResult>> LocationsAsync(
        [AsParameters] LocationsParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Groupings.TryGetValue(parameters.Grouping ?? DefaultGrouping, out var grouping))
        {
            return Unusable("Group the places by country, by town or by network.");
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultPlaces, SiteLocationsQuery.MostPlaces, "places"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var places = await telemetry
            .GetSiteLocationsAsync(
                scope,
                new SiteLocationsQuery(slice.Range, grouping, slice.Limit, slice.Offset) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new LocationsResponse(
                slice.Range.From,
                slice.Range.To,
                GroupingNames[grouping],
                places.TotalVisitors,
                places.TotalPlaces,
                places.MostVisitors,
                [
                    .. places.Places.Select(place => new LocationRow(
                        place.Place,
                        place.CountryCode,
                        place.Visitors,
                        place.PageViews)),
                ]));
    }

    /// <summary>
    /// Answers where a website's visitors came from before they arrived.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything the caller supplied is checked before the site is resolved, on the same terms as
    /// every other list here: checking in the other order would turn a bad grouping into a way of
    /// finding out which identifiers on an install are real.
    /// </para>
    /// <para>
    /// The site's own address is read here and handed to the question, because traffic from the
    /// measured site is a reader moving between its pages rather than a source. It is taken from
    /// what is stored against the site and never from the request, so a caller cannot decide whose
    /// traffic gets left out of somebody else's list.
    /// </para>
    /// </remarks>
    /// <param name="parameters">What the caller asked for.</param>
    /// <param name="scopes">Resolves the caller's authority over the site.</param>
    /// <param name="sites">Resolves the site's own address.</param>
    /// <param name="telemetry">The telemetry store.</param>
    /// <param name="clock">The clock the default window is measured back from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, a refusal, or nothing where the caller may not read this site.</returns>
    private static async Task<Results<Ok<SourcesResponse>, NotFound, ProblemHttpResult>> SourcesAsync(
        [AsParameters] SourcesParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!SourceGroupings.TryGetValue(parameters.Grouping ?? DefaultSourceGrouping, out var grouping))
        {
            return Unusable("Group the sources by kind, by site or by address.");
        }

        if (RefusalOfWithin(grouping, parameters.Within) is { } withinRefusal)
        {
            return Unusable(withinRefusal);
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultSources, SiteSourcesQuery.MostSources, "sources"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        var sources = await telemetry
            .GetSiteSourcesAsync(
                scope,
                new SiteSourcesQuery(
                    slice.Range,
                    grouping,
                    site.Domain,
                    slice.Limit,
                    slice.Offset,
                    parameters.Within)
                {
                    Population = population,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new SourcesResponse(
                slice.Range.From,
                slice.Range.To,
                SourceGroupingNames[grouping],
                sources.TotalVisitors,
                sources.TotalSources,
                sources.MostVisitors,
                [
                    .. sources.Sources.Select(source => new SourceRow(
                        source.Source,
                        source.Site,
                        source.Visitors,
                        source.PageViews,
                        source.Addresses,
                        source.OnlyAddress,
                        source.Crawlers)),
                ]));
    }

    /// <summary>
    /// Returns what the row of crawlers on a list of where a website's visitors came from is made
    /// of: each crawler by what the engine concluded it was, the name it went by and the company
    /// that confirmed it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same visitors as that row, over the same window, so the rows here add up to it. There is
    /// no question about people: no person is a crawler, and the list kept to people has no row of
    /// crawlers to open.
    /// </para>
    /// <para>
    /// A company is named only where it confirmed the visits, and a name only where it is the
    /// catalogue's — the statement reads both from the verdicts and never from what a visitor wrote.
    /// The site's own address is read from what is stored against the site, as the list of sources
    /// reads it, so both count the same visitors.
    /// </para>
    /// </remarks>
    /// <param name="parameters">What the caller asked for.</param>
    /// <param name="scopes">Resolves the caller's authority over the site.</param>
    /// <param name="sites">Resolves the site's own address.</param>
    /// <param name="telemetry">The telemetry store.</param>
    /// <param name="clock">The clock the default window is measured back from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The crawlers, a refusal, or nothing where the caller may not read this site.</returns>
    private static async Task<Results<Ok<SourceCrawlersResponse>, NotFound, ProblemHttpResult>> SourceCrawlersAsync(
        [AsParameters] SourceCrawlersParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
        ITelemetryQueries telemetry,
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

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        var crawlers = await telemetry
            .GetSiteSourceCrawlersAsync(scope, new SiteSourceCrawlersQuery(range, site.Domain), cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new SourceCrawlersResponse(
                range.From,
                range.To,
                [
                    .. crawlers.Select(crawler => new SourceCrawlerRow(
                        ReportedNames.Categories[crawler.Category],
                        crawler.Crawler,
                        crawler.Operator,
                        crawler.Visitors,
                        crawler.PageViews)),
                ]));
    }

    /// <summary>
    /// Says why the source a list is narrowed to cannot be used with its grouping.
    /// </summary>
    /// <remarks>
    /// A list of addresses is one row of a list of sites opened, so it needs that row's name and
    /// nothing else takes one. The name is held to the longest a site's can be, so a request cannot
    /// make the engine bind an arbitrary amount of text to compare against.
    /// </remarks>
    /// <param name="grouping">What each row stands for.</param>
    /// <param name="within">The source the caller asked to narrow to, if any.</param>
    /// <returns>The refusal, or <see langword="null"/> where the two go together.</returns>
    private static string? RefusalOfWithin(SourceGrouping grouping, string? within)
    {
        if (grouping != SourceGrouping.Address)
        {
            return within is null ? null : "Only a list of addresses is narrowed to one source.";
        }

        if (string.IsNullOrWhiteSpace(within))
        {
            return "Name the source whose addresses are listed.";
        }

        return within.Length > SiteSourcesQuery.LongestSourceName
            ? $"A source's name is at most {SiteSourcesQuery.LongestSourceName} characters long."
            : null;
    }

    /// <summary>
    /// Answers what a website's audience read on.
    /// </summary>
    /// <remarks>
    /// Every visitor is on exactly one row, so the caller is told the total once and the rows add
    /// up to it. Nothing is paged: there are five kinds and there always will be until the engine
    /// learns a sixth.
    /// </remarks>
    private static async Task<Results<Ok<DevicesResponse>, NotFound, ProblemHttpResult>> DevicesAsync(
        [AsParameters] OverviewParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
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

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var devices = await telemetry
            .GetSiteDeviceKindsAsync(
                scope,
                new SiteDeviceKindsQuery(range) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new DevicesResponse(
                range.From,
                range.To,
                devices.Sum(device => device.Visitors),
                [
                    .. devices.Select(device => new DeviceRow(
                        ReportedNames.Devices[device.Device],
                        device.Visitors,
                        device.PageViews)),
                ]));
    }

    /// <summary>
    /// Answers what software a website's audience used.
    /// </summary>
    /// <remarks>
    /// Everything the caller supplied is checked before the site is resolved, so a malformed
    /// request is refused identically whether or not the site exists.
    /// </remarks>
    private static async Task<Results<Ok<SoftwareResponse>, NotFound, ProblemHttpResult>> SoftwareAsync(
        [AsParameters] SoftwareParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!SoftwareGroupings.TryGetValue(parameters.Grouping ?? DefaultSoftwareGrouping, out var grouping))
        {
            return Unusable("Group the list by browser or by system.");
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultNames, SiteSoftwareQuery.MostNames, "names"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var software = await telemetry
            .GetSiteSoftwareAsync(
                scope,
                new SiteSoftwareQuery(slice.Range, grouping, slice.Limit, slice.Offset) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new SoftwareResponse(
                slice.Range.From,
                slice.Range.To,
                SoftwareGroupingNames[grouping],
                software.TotalVisitors,
                software.TotalNames,
                software.MostVisitors,
                [
                    .. software.Names.Select(name => new SoftwareRow(
                        name.Name,
                        name.Visitors,
                        name.PageViews)),
                ]));
    }

    /// <summary>
    /// Answers how a website's pages were read.
    /// </summary>
    /// <remarks>
    /// How many readings could be measured is answered beside every figure. Only the browser
    /// tracker observes any of this, so a website measured solely from its own server answers with
    /// nothing measured — which the dashboard is obliged to show as such rather than as an audience
    /// that did nothing.
    /// </remarks>
    private static async Task<Results<Ok<EngagementResponse>, NotFound, ProblemHttpResult>> EngagementAsync(
        [AsParameters] OverviewParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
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

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var reading = await telemetry
            .GetSiteEngagementAsync(
                scope,
                new SiteEngagementQuery(range) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new EngagementResponse(
                range.From,
                range.To,
                reading.TotalReadings,
                reading.MeasuredReadings,
                reading.MedianEngagedMs,
                reading.InteractedReadings,
                new DepthBands(
                    reading.Reach.Top,
                    reading.Reach.Quarter,
                    reading.Reach.Half,
                    reading.Reach.Whole)));
    }

    /// <summary>
    /// Answers which of a website's pages held attention.
    /// </summary>
    /// <remarks>
    /// Everything the caller supplied is checked before the site is resolved, so a malformed
    /// request is refused identically whether or not the site exists.
    /// </remarks>
    private static async Task<Results<Ok<PageEngagementResponse>, NotFound, ProblemHttpResult>> PageEngagementAsync(
        [AsParameters] PageEngagementParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Rankings.TryGetValue(parameters.Ranking ?? DefaultRanking, out var ranking))
        {
            return Unusable("Order the pages by attention or by depth.");
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultReadPages, SitePageEngagementQuery.MostPages, "pages"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var pages = await telemetry
            .GetSitePageEngagementAsync(
                scope,
                new SitePageEngagementQuery(slice.Range, ranking, slice.Limit, slice.Offset)
                {
                    Population = population,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new PageEngagementResponse(
                slice.Range.From,
                slice.Range.To,
                RankingNames[ranking],
                pages.TotalPages,
                pages.LongestMedianEngagedMs,
                [
                    .. pages.Pages.Select(page => new PageEngagementRow(
                        page.Path,
                        page.Readings,
                        page.MedianEngagedMs,
                        page.MedianScrollDepthPercent,
                        page.InteractedReadings)),
                ]));
    }

    /// <summary>
    /// Answers how many visits a website had, and how many were a single page.
    /// </summary>
    /// <remarks>
    /// Answered from activity rather than from stored verdicts, so it keeps step with the headline
    /// totals instead of waiting for a visit to be judged. Only visits that have finished are
    /// counted, which is why the boundaries carry an instant as well as a timeout.
    /// </remarks>
    private static async Task<Results<Ok<VisitTotalsResponse>, NotFound, ProblemHttpResult>> VisitTotalsAsync(
        [AsParameters] OverviewParameters parameters,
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

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var shape = await telemetry
            .GetSiteVisitShapeAsync(
                scope,
                new SiteVisitShapeQuery(range, Boundaries(classification.Value, clock)) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new VisitTotalsResponse(
                range.From,
                range.To,
                shape.Visits,
                shape.SinglePageVisits,
                shape.PageViews));
    }

    /// <summary>
    /// Answers which pages a website's visits began or ended on.
    /// </summary>
    /// <remarks>
    /// Everything the caller supplied is checked before the site is resolved, so a malformed
    /// request is refused identically whether or not the site exists.
    /// </remarks>
    private static async Task<Results<Ok<VisitPagesResponse>, NotFound, ProblemHttpResult>> VisitPagesAsync(
        [AsParameters] VisitPagesParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        IOptions<ClassificationOptions> classification,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Positions.TryGetValue(parameters.Position ?? DefaultPosition, out var position))
        {
            return Unusable("Count the pages visits started on or the pages they ended on.");
        }

        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultVisitPages, SiteVisitFlowQuery.MostPages, "pages"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var flow = await telemetry
            .GetSiteVisitFlowAsync(
                scope,
                new SiteVisitFlowQuery(
                    slice.Range,
                    Boundaries(classification.Value, clock),
                    position,
                    slice.Limit,
                    slice.Offset)
                {
                    Population = population,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new VisitPagesResponse(
                slice.Range.From,
                slice.Range.To,
                PositionNames[position],
                flow.TotalVisits,
                flow.TotalPaths,
                flow.MostVisits,
                [.. flow.Pages.Select(page => new VisitPageRow(page.Path, page.Visits))]));
    }

    /// <summary>
    /// Answers which pages one visit went through.
    /// </summary>
    /// <remarks>
    /// The identity is read before the site is resolved, so a value that names no visit is refused
    /// identically whether or not the site exists. What comes back names the visit in the engine's
    /// own spelling of it rather than in the caller's, so nothing a caller wrote is echoed.
    /// </remarks>
    private static async Task<Results<Ok<VisitJourneyResponse>, NotFound, ProblemHttpResult>> VisitJourneyAsync(
        [AsParameters] VisitJourneyParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
        ITelemetryQueries telemetry,
        IOptions<ClassificationOptions> classification,
        CancellationToken cancellationToken)
    {
        if (!VisitKey.TryParse(parameters.VisitKey, out var visit))
        {
            return Unusable("Ask for a visit by the identifier the visit list gives it.");
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        var journey = await telemetry
            .GetSiteVisitJourneyAsync(
                scope,
                new SiteVisitJourneyQuery(
                    visit,
                    classification.Value.IdleTimeout,
                    site.Domain,
                    SiteVisitJourneyQuery.MostSteps),
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new VisitJourneyResponse(
                visit.ToString(),
                Established(journey.Context),
                [
                    .. journey.Steps.Select(step => new VisitJourneyStep(
                        step.At,
                        step.Path,
                        step.StatusCode,
                        step.EngagedMs,
                        step.ScrollDepthPercent,
                        Operated(step.Press))),
                ]));
    }

    /// <summary>
    /// Reports what could be established about the visitor behind a visit.
    /// </summary>
    /// <remarks>
    /// Used by the visit list, the opened visit and the live row alike, so one visit is described
    /// in one vocabulary wherever it appears. The kind of source is spelled by the same vocabulary
    /// the source lists use, so one visit and the list it appears on describe the same arrival with
    /// the same word.
    /// </remarks>
    /// <param name="context">What was established.</param>
    /// <returns>The account, as the wire carries it.</returns>
    private static VisitContextResponse Established(VisitContext context) =>
        new(
            context.SendingSite,
            TrafficSources.Spelling(context.Channel),
            context.CountryCode,
            context.Town,
            context.NetworkOwner,
            ReportedNames.Devices[context.Device],
            context.Browser,
            context.OperatingSystem);

    /// <summary>
    /// What counts as one visit, and which visits have finished.
    /// </summary>
    /// <remarks>
    /// The idle timeout is the engine's own setting rather than a second copy of it, so the visits
    /// these answers count are the visits the engine is judging. A visit is treated as finished
    /// once it has been silent for a full timeout, which is the point at which falling silent has
    /// been observed rather than assumed.
    /// </remarks>
    private static VisitBoundaries Boundaries(ClassificationOptions settings, TimeProvider clock) =>
        new(settings.IdleTimeout, clock.GetUtcNow() - settings.IdleTimeout);

    private static async Task<Results<Ok<TrafficResponse>, NotFound, ProblemHttpResult>> TrafficAsync(
        [AsParameters] JudgedParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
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

        var groups = await telemetry
            .GetTrafficBreakdownAsync(scope, new TrafficBreakdownQuery(range), cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new TrafficResponse(
                range.From,
                range.To,
                groups.Sum(group => group.Sessions),
                groups.Sum(group => group.PageViews),
                [
                    .. groups.Select(group => new TrafficGroup(
                        ReportedNames.Categories[group.Category],
                        ReportedNames.Strengths[group.Strength],
                        group.Sessions,
                        group.PageViews)),
                ]));
    }

    private static async Task<Results<Ok<TrafficSeriesResponse>, NotFound, ProblemHttpResult>> TrafficSeriesAsync(
        [AsParameters] TrafficSeriesParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        IClassificationProgressStore progress,
        IOptions<ClassificationOptions> classification,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Granularities.TryGetValue(parameters.Granularity ?? string.Empty, out var granularity))
        {
            return Unusable(UnknownGranularity);
        }

        if (!RequestedWindow.TryResolve(
                parameters.From,
                parameters.To,
                RequestedWindow.LongestFor(granularity),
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

        var completeTo = await JudgedUpToAsync(scope, range, progress, classification.Value, clock, cancellationToken)
            .ConfigureAwait(false);

        var series = await telemetry
            .GetTrafficSeriesAsync(scope, new TrafficSeriesQuery(range, granularity), cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new TrafficSeriesResponse(
                range.From,
                range.To,
                GranularityNames[granularity],
                completeTo,
                [.. series.Buckets],
                [
                    .. series.Groups.Select(group => new TrafficCategorySeries(
                        ReportedNames.Categories[group.Category],
                        [.. group.Sessions],
                        [.. group.PageViews])),
                ]));
    }

    private static async Task<Results<Ok<AiCrawlersResponse>, NotFound, ProblemHttpResult>> AiCrawlersAsync(
        [AsParameters] JudgedParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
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

        var rows = await telemetry
            .GetAiCrawlerVisitsAsync(scope, new AiCrawlerVisitsQuery(range), cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(AiCrawlers(range, rows));
    }

    /// <summary>
    /// Gathers a window's AI crawler visits into the companies that confirmed them and the names
    /// nothing did.
    /// </summary>
    /// <remarks>
    /// A company's place is its own total, the busiest first and the name breaking a tie, so the same
    /// window always lists the companies in the same order. The crawlers under it, and the names
    /// beneath, keep the order the statement gave them, which is already busiest first.
    /// </remarks>
    /// <param name="range">The window counted over.</param>
    /// <param name="rows">The visits, one row per company, crawler name and purpose.</param>
    /// <returns>The answer.</returns>
    private static AiCrawlersResponse AiCrawlers(TimeRange range, IReadOnlyList<AiCrawlerVisitsRow> rows)
    {
        var companies = rows
            .Where(row => row.Confirmed)
            .GroupBy(row => row.Operator, StringComparer.Ordinal)
            .Select(company => new AiCompanyVisits(
                company.Key,
                company.Sum(row => row.Sessions),
                company.Sum(row => row.PageViews),
                [.. company.Select(Crawler)]))
            .OrderByDescending(company => company.Visits)
            .ThenBy(company => company.Name, StringComparer.Ordinal)
            .ToList();

        var claimed = rows.Where(row => !row.Confirmed).ToList();

        return new AiCrawlersResponse(
            range.From,
            range.To,
            companies,
            new AiCrawlerClaims(
                claimed.Sum(row => row.Sessions),
                claimed.Sum(row => row.PageViews),
                [.. claimed.Select(Crawler)]));

        static AiCrawlerVisits Crawler(AiCrawlerVisitsRow row) =>
            new(row.Crawler, row.Purpose, row.Sessions, row.PageViews);
    }

    /// <summary>
    /// Answers with individual judged visits and the case behind each verdict.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything the caller supplied — the paging, the window, and what they narrowed to — is
    /// checked before the site is resolved, so a malformed request is refused identically whether
    /// or not the site exists.
    /// </para>
    /// <para>
    /// The site's own address is read from the catalogue rather than from the request, because a
    /// narrowing may ask which site sent a visit and a measured site is never one of its own
    /// sources — so a caller who could name it could decide what somebody else's traffic is said to
    /// have come from.
    /// </para>
    /// </remarks>
    private static async Task<Results<Ok<VisitsResponse>, NotFound, ProblemHttpResult>> VisitsAsync(
        [AsParameters] VisitsParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
        ITelemetryQueries telemetry,
        IOptions<ClassificationOptions> classification,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!TryReadSlice(
                new ListRequest(parameters.Limit, parameters.Offset, parameters.From, parameters.To),
                new ListBounds(DefaultVisits, JudgedSessionsQuery.MostSessions, "visits"),
                clock,
                out var slice,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadNarrowing(parameters, out var narrowing, out refusal))
        {
            return Unusable(refusal);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        var visits = await telemetry
            .GetJudgedSessionsAsync(
                scope,
                new JudgedSessionsQuery(
                    slice.Range,
                    classification.Value.IdleTimeout,
                    site.Domain,
                    slice.Limit,
                    slice.Offset)
                {
                    Narrowing = narrowing,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new VisitsResponse(
                slice.Range.From,
                slice.Range.To,
                visits.TotalVisits,
                [.. visits.Visits.Select(Describe)]));
    }

    /// <summary>
    /// Answers what each detail of a period's judged visits held, so a reader is offered what is
    /// there rather than a list of things that never happened.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Most of these are open sets nobody could write down in advance — a search engine may be
    /// recorded under any of several names, and a page's address is whatever the site chose — so
    /// the only honest way to offer them is to report what this site's own traffic held. Counted
    /// per visit and over the whole period rather than over anything else the reader has narrowed
    /// to, so a value offered as four hundred hands back four hundred, and one question has one
    /// answer however a list is being read.
    /// </para>
    /// <para>
    /// Answering rebuilds the whole period's visits from the activity behind them, which an
    /// unnarrowed list does only for the page it shows, so this is a question to ask while somebody
    /// is choosing what to narrow to and not before.
    /// </para>
    /// </remarks>
    private static async Task<Results<Ok<VisitFacetsResponse>, NotFound, ProblemHttpResult>> VisitFacetsAsync(
        [AsParameters] JudgedParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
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

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        var held = await telemetry
            .GetSiteVisitFacetsAsync(
                scope,
                new SiteVisitFacetsQuery(range, classification.Value.IdleTimeout, site.Domain),
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new VisitFacetsResponse(
                range.From,
                range.To,
                Counted(held.Devices, kind => ReportedNames.Devices[kind]),
                Counted(held.SourceKinds, TrafficSources.Spelling),
                Counted(held.Browsers),
                Counted(held.OperatingSystems),
                Counted(held.Countries),
                Counted(held.Towns),
                Counted(held.Networks),
                Counted(held.Sources),
                Counted(held.EntryPages)));
    }

    /// <summary>
    /// Reports the values one detail held, in the order the store offered them.
    /// </summary>
    /// <param name="held">What the detail held, commonest first.</param>
    /// <returns>The same, as the wire reports it.</returns>
    private static IReadOnlyList<VisitDetailRow> Counted(ImmutableArray<VisitDetailCount<string>> held) =>
        Counted(held, value => value);

    /// <summary>
    /// Reports the members of a closed set one detail held, spelled the way the wire spells them.
    /// </summary>
    /// <typeparam name="T">The set the detail is drawn from.</typeparam>
    /// <param name="held">What the detail held, commonest first.</param>
    /// <param name="spelling">How a member is written where a caller names it.</param>
    /// <returns>The same, as the wire reports it.</returns>
    private static IReadOnlyList<VisitDetailRow> Counted<T>(
        ImmutableArray<VisitDetailCount<T>> held,
        Func<T, string> spelling) =>
        [.. held.Select(one => new VisitDetailRow(spelling(one.Value), one.Visits))];

    /// <summary>
    /// Reads what a caller narrowed a list of visits to, refusing anything outside the vocabulary.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A name from a closed set is resolved through the same table the answers are written with, so
    /// a value this product does not report cannot be asked for either, and what comes out is a
    /// member rather than text. The rest are compared literally against what the store holds, and
    /// are bounded by how many may be named at once rather than by how long any one of them is:
    /// they are carried to the store as values and never as statement text, so there is nothing to
    /// escape, and a page's address is as long as it is.
    /// </para>
    /// <para>
    /// Every dimension is read before anything is refused, and the caller is told the first thing
    /// wrong rather than all of it. Called before the site is resolved, so a question outside the
    /// vocabulary is refused identically whether or not the site exists.
    /// </para>
    /// </remarks>
    /// <param name="asked">What the caller supplied.</param>
    /// <param name="narrowing">What it means, where it was usable.</param>
    /// <param name="refusal">Why it was not, where it was not.</param>
    /// <returns><see langword="true"/> when the request can be answered as asked.</returns>
    private static bool TryReadNarrowing(
        VisitsParameters asked,
        out VisitNarrowing narrowing,
        out string? refusal)
    {
        narrowing = VisitNarrowing.Nothing;

        var refusals = new List<string>();

        var categories = Chosen(asked.Category, ReportedNames.CategoriesByName, UnreachedCategory, refusals);
        var leastStrength = Band(asked.Strength, refusals);
        var leastPages = Pages(asked.MinPages, refusals);
        var devices = Chosen(asked.Device, ReportedNames.DevicesByName, UnreachedDevice, refusals);
        var sourceKinds = Chosen(asked.SourceKind, TrafficSources.Kinds, UnreachedSourceKind, refusals);
        var browsers = Named(asked.Browser, refusals);
        var systems = Named(asked.System, refusals);
        var countries = Named(asked.Country, refusals);
        var towns = Named(asked.Town, refusals);
        var networks = Named(asked.Network, refusals);
        var sources = Named(asked.Source, refusals);
        var entryPages = Named(asked.EntryPage, refusals);

        if (refusals.Count > 0)
        {
            refusal = refusals[0];

            return false;
        }

        narrowing = new VisitNarrowing
        {
            Categories = categories,
            LeastStrength = leastStrength,
            LeastPages = leastPages,
            Devices = devices,
            SourceKinds = sourceKinds,
            Browsers = browsers,
            OperatingSystems = systems,
            Countries = countries,
            Towns = towns,
            Networks = networks,
            Sources = sources,
            EntryPages = entryPages,
        };

        refusal = null;

        return true;
    }

    /// <summary>
    /// Resolves names a caller supplied into members of a closed set.
    /// </summary>
    /// <typeparam name="T">The set being narrowed to.</typeparam>
    /// <param name="asked">The names, or nothing where the caller named none.</param>
    /// <param name="vocabulary">The member each name stands for.</param>
    /// <param name="refusal">What to say when one of them stands for nothing.</param>
    /// <param name="refusals">Where to record that, so every dimension is read before any is refused.</param>
    /// <returns>The members, or an empty set where none were named or one could not be resolved.</returns>
    private static ImmutableArray<T> Chosen<T>(
        string[]? asked,
        FrozenDictionary<string, T> vocabulary,
        string refusal,
        List<string> refusals)
        where T : struct, Enum
    {
        if (asked is null or [])
        {
            return [];
        }

        var chosen = ImmutableArray.CreateBuilder<T>(asked.Length);

        foreach (var name in asked)
        {
            if (!vocabulary.TryGetValue(name, out var member))
            {
                refusals.Add(refusal);

                return [];
            }

            chosen.Add(member);
        }

        return chosen.DrainToImmutable();
    }

    /// <summary>
    /// Takes values to be compared against what the store holds, or refuses more than anyone means.
    /// </summary>
    /// <remarks>
    /// Nothing is validated beyond how many were named, and deliberately: these are compared
    /// literally against recorded text, so the only wrong answer a strange one can produce is no
    /// rows. An empty value is kept, because it is what the store holds where nothing could be
    /// established and asking for it asks to see those visits.
    /// </remarks>
    /// <param name="asked">The values, or nothing where the caller named none.</param>
    /// <param name="refusals">Where to record that too many were named.</param>
    /// <returns>The values, or an empty set where none were named or too many were.</returns>
    private static ImmutableArray<string> Named(string[]? asked, List<string> refusals)
    {
        if (asked is null or [])
        {
            return [];
        }

        if (asked.Length > VisitNarrowing.MostValues)
        {
            refusals.Add($"Narrow to at most {VisitNarrowing.MostValues} values at a time.");

            return [];
        }

        return [.. asked];
    }

    /// <summary>
    /// Reads the lowest band of evidence worth returning.
    /// </summary>
    /// <param name="asked">The band, or nothing for every band.</param>
    /// <param name="refusals">Where to record that it is not a band this product reports.</param>
    /// <returns>The band, or nothing where none was named or the name stood for none.</returns>
    private static EvidenceStrength? Band(string? asked, List<string> refusals)
    {
        if (string.IsNullOrEmpty(asked))
        {
            return null;
        }

        if (!ReportedNames.StrengthsByName.TryGetValue(asked, out var strength))
        {
            refusals.Add("Narrow to a strength of evidence this product reports, or leave it out for any.");

            return null;
        }

        return strength;
    }

    /// <summary>
    /// Reads the fewest pages a visit must have gone to.
    /// </summary>
    /// <param name="asked">The figure, or nothing for every visit.</param>
    /// <param name="refusals">Where to record that it asks for fewer pages than a visit can have.</param>
    /// <returns>The figure, or nought where none was named or it was below nought.</returns>
    private static int Pages(int? asked, List<string> refusals)
    {
        var least = asked ?? 0;

        if (least < 0)
        {
            refusals.Add("Ask for visits that went to no pages or more.");

            return 0;
        }

        return least;
    }

    private static VisitSummary Describe(JudgedSession visit) => new(
        visit.SessionKey,
        visit.StartedAt,
        visit.EndedAt,
        visit.PageCount,
        [.. visit.Surfaces.Select(surface => ReportedNames.Surfaces[surface])],
        ReportedNames.Categories[visit.Verdict.Category],
        ReportedNames.Strengths[visit.Verdict.Strength],
        visit.Verdict.RulesetVersion.ToString(),
        [.. visit.Verdict.Supporting.Select(Explain)],
        [.. visit.Verdict.Contradicting.Select(Explain)],
        Established(visit.Context),
        visit.EntryPath);

    private static VisitReason Explain(Signal signal) => new(
        signal.Code,
        ReportedNames.Directions[signal.Direction],
        signal.Weight,
        signal.Parameters);

    /// <summary>
    /// Answers what is happening on a site at this moment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The one reading in this product that takes no window. What "now" is comes from the engine's
    /// clock and how far back it reaches is what counts as still being here, so there is nothing
    /// about the present moment a caller could name — which is also what lets a screen renewing
    /// itself ask the same question every time and keep the last answer while the next is on its way.
    /// </para>
    /// <para>
    /// Answered without storing anything and without asking a name server about anybody. It is a
    /// reading of a stretch of minutes that is still running, not a verdict, and most visitors in it
    /// are carried back with nothing said about them at all.
    /// </para>
    /// </remarks>
    private static async Task<Results<Ok<LiveResponse>, NotFound>> LiveAsync(
        [AsParameters] LiveParameters parameters,
        ITenantScopeProvider scopes,
        ISiteCatalog sites,
        LiveTrafficReader live,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var site = await sites.FindAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        // An answer about this moment is out of date the instant it is given, and the address it was
        // asked at says nothing about who asked — so a cache between here and the reader holding one
        // would hand somebody else's site to whoever asked next. Some of these answers carry a
        // renewed sign-in with them, which makes that a way of handing over a session rather than
        // merely a stale figure.
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Vary = "Cookie";

        var reading = await live.ReadAsync(scope, site.Domain, cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(new LiveResponse(
            reading.At,
            reading.From,
            reading.VisitorsSeen,
            new LiveArrivalsResponse(
                reading.Arrivals.Search,
                reading.Arrivals.Assistant,
                reading.Arrivals.Social,
                reading.Arrivals.Link),
            [.. reading.Visitors.Select(Here)],
            [.. reading.Minutes.Select(Minute)],
            [.. reading.Pages.Select(page => new LivePageRow(page.Path, page.Visitors))]));
    }

    /// <summary>
    /// Reports one minute of the reading, and how many of its pages went to the visitors each kind of
    /// site sent.
    /// </summary>
    /// <param name="minute">The minute.</param>
    /// <returns>The minute, as the wire carries it.</returns>
    private static LiveMinuteRow Minute(LiveMinute minute) => new(
        minute.Start,
        minute.PageViews,
        new LivePagesSentByResponse(
            minute.SentBy.Search,
            minute.SentBy.Assistant,
            minute.SentBy.Social,
            minute.SentBy.Link));

    /// <summary>
    /// Reports one visitor who is here, and what may be said about them.
    /// </summary>
    /// <remarks>
    /// A visitor nothing may yet be said about carries no conclusion at all rather than a placeholder
    /// one. There is no category in the vocabulary meaning "we have not looked long enough", and
    /// borrowing one that means something else would be this product saying a thing it does not know
    /// in order to fill a column.
    /// </remarks>
    /// <param name="reading">The visitor, and the conclusion where there is one.</param>
    /// <returns>The row, as the wire carries it.</returns>
    private static LiveVisitorSummary Here(LiveReading reading) => new(
        reading.Visitor.VisitorKey,
        reading.Visitor.Evidence.StartedAt,
        reading.Visitor.Evidence.EndedAt,
        reading.Visitor.Evidence.PageCount,
        reading.Visitor.CurrentPath,
        reading.Named is null ? null : ReportedNames.Categories[reading.Named.Category],
        reading.Named is null ? null : ReportedNames.Strengths[reading.Named.Strength],
        reading.Named?.RulesetVersion.ToString(),
        reading.Named is null ? [] : [.. reading.Named.Supporting.Select(Explain)],
        reading.Named is null ? [] : [.. reading.Named.Contradicting.Select(Explain)],
        reading.Visitor.ConfirmedOperator,
        reading.Visitor.AutonomousSystem,
        Established(reading.Visitor.Context),
        reading.Visitor.SeenArriving);

    /// <summary>
    /// Answers what one visitor who is here has been doing, over the minutes of the reading their
    /// row was drawn from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The key and the instant are read before the site is resolved, so a value that could name
    /// nobody, or a reading nobody could have taken, is refused identically whether or not the site
    /// exists. What comes back names the visitor in the spelling the reading of who is here used and
    /// the instant as the engine holds it, so nothing a caller wrote is echoed.
    /// </para>
    /// <para>
    /// A key naming somebody who has since left the stretch of minutes is answered with an empty
    /// trail rather than with a refusal, because a visitor going is what happens to every visitor
    /// and is not an error. It is also why this cannot be used to find out which keys are real.
    /// </para>
    /// </remarks>
    private static async Task<Results<Ok<LiveTrailResponse>, NotFound, ProblemHttpResult>> LiveTrailAsync(
        [AsParameters] LiveTrailParameters parameters,
        ITenantScopeProvider scopes,
        LiveTrafficReader live,
        TimeProvider clock,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!VisitorKeys.IsWellFormed(parameters.VisitorKey))
        {
            return Unusable("Ask about a visitor by the identifier the live reading gives them.");
        }

        var at = parameters.At ?? clock.GetUtcNow();

        if (!live.IsAboutNow(at))
        {
            return Unusable("Ask for a trail under a reading taken recently.");
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        // Asked again under every reading for as long as somebody has the row open, on the same
        // terms as the reading it was opened from.
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Vary = "Cookie";

        var trail = await live
            .ReadTrailAsync(scope, parameters.VisitorKey!, at, cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(new LiveTrailResponse(
            parameters.VisitorKey!,
            trail.At,
            [
                .. trail.Steps.Select(step => new VisitJourneyStep(
                    step.At,
                    step.Path,
                    step.StatusCode,
                    step.EngagedMs,
                    step.ScrollDepthPercent,
                    Operated(step.Press))),
            ]));
    }

    private static async Task<Results<Ok<IReadOnlyList<SiteSummary>>, UnauthorizedHttpResult>> ListAsync(
        ISiteDirectory directory,
        ICurrentPrincipalAccessor caller,
        CancellationToken cancellationToken)
    {
        var userId = caller.GetUserId();

        if (userId is null)
        {
            return TypedResults.Unauthorized();
        }

        var sites = await directory.ListForUserAsync(userId.Value, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<SiteSummary> summaries =
        [
            .. sites.Select(site => new SiteSummary(
                site.Id,
                site.Domain,
                site.DisplayName,
                site.TimeZoneId,
                RoleNames[site.Role])),
        ];

        return TypedResults.Ok(summaries);
    }

    /// <summary>
    /// Adds a website.
    /// </summary>
    /// <remarks>
    /// Every refusal that is about the caller rather than about what they typed answers the same
    /// way, so this cannot be used to find out who owns what on an installation.
    /// </remarks>
    private static async Task<Results<Ok<SiteSummary>, UnauthorizedHttpResult, ForbidHttpResult, ProblemHttpResult>> AddAsync(
        AddSiteRequest? request,
        ISiteDirectory directory,
        ICurrentPrincipalAccessor caller,
        CancellationToken cancellationToken)
    {
        var userId = caller.GetUserId();

        if (userId is null)
        {
            return TypedResults.Unauthorized();
        }

        if (request is null)
        {
            return Unaddable();
        }

        var addition = await directory
            .AddAsync(
                userId.Value,
                new NewSite(request.Domain ?? string.Empty, request.TimeZoneId ?? string.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        return addition.Outcome switch
        {
            SiteAdditionOutcome.Added when addition.Added is { } added => TypedResults.Ok(
                new SiteSummary(
                    added.Id,
                    added.Domain,
                    added.DisplayName,
                    added.TimeZoneId,
                    RoleNames[added.Role])),
            SiteAdditionOutcome.NotAllowed => TypedResults.Forbid(),
            SiteAdditionOutcome.AlreadyMeasured => AlreadyMeasured(),
            SiteAdditionOutcome.LimitReached => LimitReached(),
            _ => Unaddable(),
        };
    }

    /// <summary>
    /// Removes a website.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The identifier in the path is not a secret — it is printed in the tracking snippet on every
    /// page the website measures — so what stands between somebody and another person's website is
    /// the owner's role, the proof-of-origin pair every state-changing endpoint carries, and the
    /// confirmation the dashboard asks for before it sends this. Nothing about the request itself
    /// is trusted.
    /// </para>
    /// <para>
    /// A website nobody signed in has a role on and one that was never there answer identically,
    /// as everywhere else, so this cannot be used to discover which identifiers are real.
    /// </para>
    /// </remarks>
    private static async Task<Results<NoContent, NotFound, ForbidHttpResult, ProblemHttpResult>> RemoveAsync(
        Guid siteId,
        ITenantScopeProvider scopes,
        ISiteDirectory directory,
        ICurrentPrincipalAccessor caller,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(siteId, cancellationToken).ConfigureAwait(false);
        var userId = caller.GetUserId();

        if (scope is null || userId is null)
        {
            return TypedResults.NotFound();
        }

        if (scope.Role != SiteRole.Owner)
        {
            return TypedResults.Forbid();
        }

        var removal = await directory.RemoveAsync(userId.Value, siteId, cancellationToken).ConfigureAwait(false);

        return removal.Outcome switch
        {
            SiteRemovalOutcome.Removed => TypedResults.NoContent(),
            SiteRemovalOutcome.OnlyOne => OnlyOne(),
            _ => TypedResults.NotFound(),
        };
    }

    /// <summary>Names the reason a website could not be built from what was asked for.</summary>
    private const string DetailsRejectedCode = "SiteDetailsRejected";

    /// <summary>Names the reason a website is already being measured here.</summary>
    private const string AlreadyMeasuredCode = "SiteAlreadyMeasured";

    /// <summary>Names the reason a website is the last one its owner has.</summary>
    private const string OnlyOneCode = "SiteIsOnlyOne";

    /// <summary>Names the reason an account is measuring as many websites as it may.</summary>
    private const string LimitReachedCode = "SiteLimitReached";

    private static ProblemHttpResult Unaddable() =>
        Refused(
            "That website could not be added.",
            StatusCodes.Status400BadRequest,
            new RefusedReason(
                DetailsRejectedCode,
                "Give the address of the website, such as blog.example.com, and choose the time "
                    + "zone its days should be counted in."));

    private static ProblemHttpResult AlreadyMeasured() =>
        Refused(
            "That website is already here.",
            StatusCodes.Status409Conflict,
            new RefusedReason(
                AlreadyMeasuredCode,
                "It is already in the list of websites you can switch between."));

    /// <summary>
    /// Refuses a website because the account has no room left for one.
    /// </summary>
    /// <remarks>
    /// The detail says only that there is no room, and never how much room there is or what would
    /// give them more. Both belong to the edition that sells the room, and it says them on its own
    /// screen where it can say them accurately.
    /// </remarks>
    private static ProblemHttpResult LimitReached() =>
        Refused(
            "That website could not be added.",
            StatusCodes.Status409Conflict,
            new RefusedReason(
                LimitReachedCode,
                "You are already measuring as many websites as your account allows."));

    private static ProblemHttpResult OnlyOne() =>
        Refused(
            "That website cannot be removed.",
            StatusCodes.Status409Conflict,
            new RefusedReason(
                OnlyOneCode,
                "It is the only website you own. Add another one first, then remove this."));

    /// <summary>
    /// Refuses with a reason the dashboard can write its own sentence for.
    /// </summary>
    /// <param name="title">What went wrong, in one line.</param>
    /// <param name="status">The status to answer with.</param>
    /// <param name="reason">The specific reason.</param>
    /// <returns>The refusal.</returns>
    private static ProblemHttpResult Refused(string title, int status, RefusedReason reason) =>
        TypedResults.Problem(
            title: title,
            detail: reason.Description,
            statusCode: status,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["problems"] = new[] { reason },
            });

    private static async Task<Results<Ok<OverviewResponse>, NotFound, ProblemHttpResult>> OverviewAsync(
        [AsParameters] OverviewParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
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

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var totals = await telemetry
            .GetOverviewAsync(scope, new OverviewQuery(range) { Population = population }, cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new OverviewResponse(range.From, range.To, totals.PageViews, totals.Visitors, totals.Events));
    }

    /// <summary>
    /// Answers one measure in buckets across a period.
    /// </summary>
    /// <remarks>
    /// Counted for everybody, the answer is complete to the end of its own window, because every
    /// report counts as it arrives. Counted for people, it is complete only to where the judging
    /// has reached: a visit is judged once it has been silent long enough to have ended, so the
    /// buckets past that instant hold fewer people than they eventually will, and the answer says
    /// where that begins.
    /// </remarks>
    private static async Task<Results<Ok<SeriesResponse>, NotFound, ProblemHttpResult>> SeriesAsync(
        [AsParameters] SeriesParameters parameters,
        ITenantScopeProvider scopes,
        ITelemetryQueries telemetry,
        IClassificationProgressStore progress,
        IOptions<ClassificationOptions> classification,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Metrics.TryGetValue(parameters.Metric ?? string.Empty, out var metric))
        {
            return Unusable(UnknownMetric);
        }

        if (!Granularities.TryGetValue(parameters.Granularity ?? string.Empty, out var granularity))
        {
            return Unusable(UnknownGranularity);
        }

        if (!RequestedWindow.TryResolve(
                parameters.From,
                parameters.To,
                RequestedWindow.LongestFor(granularity),
                clock,
                out var range,
                out var refusal))
        {
            return Unusable(refusal);
        }

        if (!TryReadPopulation(parameters.Only, out var population))
        {
            return Unusable(UnknownPopulation);
        }

        var scope = await scopes.ResolveAsync(parameters.SiteId, cancellationToken).ConfigureAwait(false);

        if (scope is null)
        {
            return TypedResults.NotFound();
        }

        var completeTo = population == Population.People
            ? await JudgedUpToAsync(scope, range, progress, classification.Value, clock, cancellationToken)
                .ConfigureAwait(false)
            : range.To;

        var points = await telemetry
            .GetTimeSeriesAsync(
                scope,
                new TimeSeriesQuery(range, granularity, metric) { Population = population },
                cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(
            new SeriesResponse(
                range.From,
                range.To,
                MetricNames[metric],
                GranularityNames[granularity],
                completeTo,
                [.. points.Select(point => new SeriesPoint(point.BucketStart, point.Value))]));
    }

    /// <summary>
    /// What a list request asked for, before any of it has been checked.
    /// </summary>
    /// <param name="Limit">How many rows to return, or nothing to take the list's own default.</param>
    /// <param name="Offset">How many leading rows to pass over, or nothing for none.</param>
    /// <param name="From">Inclusive start of the window.</param>
    /// <param name="To">Exclusive end of the window.</param>
    private readonly record struct ListRequest(
        int? Limit,
        int? Offset,
        DateTimeOffset? From,
        DateTimeOffset? To);

    /// <summary>
    /// A checked list request: how much to return, from where, over which window.
    /// </summary>
    /// <param name="Limit">How many rows to return.</param>
    /// <param name="Offset">How many leading rows to pass over.</param>
    /// <param name="Range">The window to count over.</param>
    private readonly record struct ListSlice(int Limit, int Offset, TimeRange Range);

    /// <summary>
    /// Checks the paging and the window a list request asked for.
    /// </summary>
    /// <param name="asked">What the caller supplied.</param>
    /// <param name="bounds">What this particular list allows.</param>
    /// <param name="clock">Where now comes from.</param>
    /// <param name="slice">The checked request, where it was usable.</param>
    /// <param name="refusal">Why it was not, where it was not.</param>
    /// <returns><see langword="true"/> when the request can be answered as asked.</returns>
    /// <remarks>
    /// The paging is read as every list's is (<see cref="QueryVocabulary.TryReadPaging"/>), and the window
    /// after it. Called before the site is resolved, so a malformed request is refused identically whether
    /// or not the site exists.
    /// </remarks>
    private static bool TryReadSlice(
        ListRequest asked,
        ListBounds bounds,
        TimeProvider clock,
        out ListSlice slice,
        out string? refusal)
    {
        slice = default;

        if (!TryReadPaging(asked.Limit, asked.Offset, bounds, out var paging, out refusal))
        {
            return false;
        }

        if (!RequestedWindow.TryResolve(
                asked.From,
                asked.To,
                RequestedWindow.Longest,
                clock,
                out var range,
                out refusal))
        {
            return false;
        }

        slice = new ListSlice(paging.Limit, paging.Offset, range);

        return true;
    }
}

/// <summary>
/// What the questions about a period's activity that take nothing but a window read from the
/// path and the query string.
/// </summary>
/// <param name="SiteId">The site to summarise.</param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct OverviewParameters(
    Guid SiteId,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] string? Only);

/// <summary>
/// What the two questions answered from verdicts alone read from the path and the query string.
/// </summary>
/// <remarks>
/// No population: a verdict already says what each visit was, and these answers carry every
/// conclusion for the caller to read by.
/// </remarks>
/// <param name="SiteId">The site to read.</param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
internal readonly record struct JudgedParameters(
    Guid SiteId,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To);

/// <summary>
/// What the series endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Metric">Either <c>pageviews</c> or <c>visitors</c>.</param>
/// <param name="Granularity">
/// <c>hour</c>, <c>day</c>, <c>week</c> or <c>month</c>. Hours are cut over a period of up to 31
/// days, and everything else over a period of up to 400.
/// </param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct SeriesParameters(
    Guid SiteId,
    [FromQuery] string? Metric,
    [FromQuery] string? Granularity,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] string? Only);

/// <summary>
/// What the traffic series endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Granularity">
/// <c>hour</c>, <c>day</c>, <c>week</c> or <c>month</c>. Hours are cut over a period of up to 31
/// days, and everything else over a period of up to 400.
/// </param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
internal readonly record struct TrafficSeriesParameters(
    Guid SiteId,
    [FromQuery] string? Granularity,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To);

/// <summary>
/// What the pages endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
/// <param name="Limit">How many pages to return. Defaults to a list somebody reads in one glance.</param>
/// <param name="Offset">How many of the busiest pages to pass over first. Defaults to none.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct PagesParameters(
    Guid SiteId,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the locations endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Grouping">What each row should stand for: <c>country</c> or <c>town</c>.</param>
/// <param name="From">Inclusive start of the window.</param>
/// <param name="To">Exclusive end of the window.</param>
/// <param name="Limit">How many places to return.</param>
/// <param name="Offset">How many of the busiest places to pass over first.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct LocationsParameters(
    Guid SiteId,
    [FromQuery] string? Grouping,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the sources endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Grouping">
/// What each row should stand for: <c>kind</c>, <c>site</c> or <c>address</c>.
/// </param>
/// <param name="Within">
/// The source whose addresses are listed, as a list of sites names it. Required by
/// <c>address</c> and refused by the other groupings.
/// </param>
/// <param name="From">Inclusive start of the window.</param>
/// <param name="To">Exclusive end of the window.</param>
/// <param name="Limit">How many sources to return.</param>
/// <param name="Offset">How many of the busiest sources to pass over first.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct SourcesParameters(
    Guid SiteId,
    [FromQuery] string? Grouping,
    [FromQuery] string? Within,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the endpoint listing the crawlers among a website's visitors reads from the path and the
/// query string.
/// </summary>
/// <remarks>
/// No population and no slice: the crawlers are only ever counted among everybody, and the list is
/// bounded by the catalogue of names rather than by the traffic.
/// </remarks>
/// <param name="SiteId">The site to read.</param>
/// <param name="From">Inclusive start of the window. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the window. Defaults to now.</param>
internal readonly record struct SourceCrawlersParameters(
    Guid SiteId,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To);

/// <summary>
/// What the software endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Grouping">What each row should stand for: <c>browser</c> or <c>system</c>.</param>
/// <param name="From">Inclusive start of the window.</param>
/// <param name="To">Exclusive end of the window.</param>
/// <param name="Limit">How many names to return.</param>
/// <param name="Offset">How many of the commonest names to pass over first.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct SoftwareParameters(
    Guid SiteId,
    [FromQuery] string? Grouping,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the operated-controls endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Grouping">What to gather by: <c>control</c> or <c>destination</c>.</param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
/// <param name="Limit">How many rows to return. Defaults to a screenful.</param>
/// <param name="Offset">How many of the most pressed to pass over first. Defaults to none.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct ActionsParameters(
    Guid SiteId,
    [FromQuery] string? Grouping,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the visits endpoint reads from the path and the query string.
/// </summary>
/// <remarks>
/// Every narrowing may be named as often as the caller likes and means "any of these"; left out,
/// it means all of them. The nine after the verdict's own three describe what a visit was rather
/// than what it was concluded to be, and each value is spelled exactly as the answer that offered
/// it spells it.
/// </remarks>
/// <param name="SiteId">The site to list visits for.</param>
/// <param name="From">Inclusive start of the period. Defaults to a week before the end.</param>
/// <param name="To">Exclusive end of the period. Defaults to now.</param>
/// <param name="Limit">How many visits to return. Defaults to a screenful.</param>
/// <param name="Offset">How many of the most recent visits to pass over first. Defaults to none.</param>
/// <param name="Category">
/// Which conclusions to return, named once each. Absent for all of them.
/// </param>
/// <param name="Strength">The lowest band of evidence worth returning. Absent for every band.</param>
/// <param name="MinPages">The fewest pages a visit must have gone to. Defaults to none.</param>
/// <param name="Device">Which kinds of device the visitors were on. Absent for all of them.</param>
/// <param name="SourceKind">Which kinds of place sent them. Absent for all of them.</param>
/// <param name="Browser">Which browsers they arrived with. Absent for all of them.</param>
/// <param name="System">Which systems those browsers were running on. Absent for all of them.</param>
/// <param name="Country">
/// Which countries they arrived from, as the two-letter codes the answers report. Absent for all
/// of them.
/// </param>
/// <param name="Town">Which towns and cities within them. Absent for all of them.</param>
/// <param name="Network">Who runs the networks they arrived over. Absent for all of them.</param>
/// <param name="Source">Which sites sent them. Absent for all of them.</param>
/// <param name="EntryPage">Which pages they began on. Absent for all of them.</param>
internal readonly record struct VisitsParameters(
    Guid SiteId,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string[]? Category,
    [FromQuery] string? Strength,
    [FromQuery] int? MinPages,
    [FromQuery] string[]? Device,
    [FromQuery] string[]? SourceKind,
    [FromQuery] string[]? Browser,
    [FromQuery] string[]? System,
    [FromQuery] string[]? Country,
    [FromQuery] string[]? Town,
    [FromQuery] string[]? Network,
    [FromQuery] string[]? Source,
    [FromQuery] string[]? EntryPage);

/// <summary>
/// What the page-reading endpoint reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Ranking">What to order the pages by: <c>attention</c> or <c>depth</c>.</param>
/// <param name="From">Inclusive start of the window.</param>
/// <param name="To">Exclusive end of the window.</param>
/// <param name="Limit">How many pages to return.</param>
/// <param name="Offset">How many of the leading pages to pass over first.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct PageEngagementParameters(
    Guid SiteId,
    [FromQuery] string? Ranking,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the arrival and departure list reads from the path and the query string.
/// </summary>
/// <param name="SiteId">The site to count over.</param>
/// <param name="Position">Which end of a visit to count: <c>entry</c> or <c>exit</c>.</param>
/// <param name="From">Inclusive start of the window.</param>
/// <param name="To">Exclusive end of the window.</param>
/// <param name="Limit">How many pages to return.</param>
/// <param name="Offset">How many of the commonest pages to pass over first.</param>
/// <param name="Only">
/// Who the answer is about: <c>people</c> for the visits the engine concluded were people alone,
/// or absent for everybody.
/// </param>
internal readonly record struct VisitPagesParameters(
    Guid SiteId,
    [FromQuery] string? Position,
    [FromQuery] DateTimeOffset? From,
    [FromQuery] DateTimeOffset? To,
    [FromQuery] int? Limit,
    [FromQuery] int? Offset,
    [FromQuery] string? Only);

/// <summary>
/// What the journey endpoint reads from the path.
/// </summary>
/// <remarks>
/// No window: a visit's identity already says when it began, and a journey is the whole of one
/// visit rather than a slice of a period.
/// </remarks>
/// <param name="SiteId">The site the visit belongs to.</param>
/// <param name="VisitKey">The visit, as the visit list names it.</param>
internal readonly record struct VisitJourneyParameters(Guid SiteId, string? VisitKey);

/// <summary>Which website is being watched.</summary>
/// <param name="SiteId">The website.</param>
internal readonly record struct LiveParameters(Guid SiteId);

/// <summary>
/// What the live trail endpoint reads from the path and the query string.
/// </summary>
/// <remarks>
/// No window of its own: the stretch a trail covers is the stretch of the reading its row was drawn
/// from, so what travels is that reading's instant, and the engine reaches back from it exactly as
/// it did for the row. Left out, the trail is read about the present moment.
/// </remarks>
/// <param name="SiteId">The website.</param>
/// <param name="VisitorKey">The visitor, as the live reading names them.</param>
/// <param name="At">The instant of the reading the row was drawn from, as that reading reported it.</param>
internal readonly record struct LiveTrailParameters(
    Guid SiteId,
    string? VisitorKey,
    [FromQuery] DateTimeOffset? At);
