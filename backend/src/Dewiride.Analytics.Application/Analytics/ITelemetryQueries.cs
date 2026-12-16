using System.Collections.Immutable;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Classification.Sessions;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Application.Analytics;

/// <summary>
/// Reads the telemetry store.
/// </summary>
/// <remarks>
/// Every method takes a <see cref="TenantScope"/>, which can only be produced by
/// <see cref="ITenantScopeProvider"/> after it has checked membership. Tenant isolation is
/// therefore a property of the type signature rather than a rule implementers are asked to
/// remember: there is no way to express a telemetry read without having been authorised for
/// the site it reads.
/// </remarks>
public interface ITelemetryQueries
{
    /// <summary>Returns headline totals for a site over a window.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to summarise.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The totals.</returns>
    Task<OverviewResult> GetOverviewAsync(
        TenantScope scope,
        OverviewQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one metric bucketed over time.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The metric, window and bucket size.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The buckets, in ascending time order, with empty buckets present and zeroed.</returns>
    Task<IReadOnlyList<TimeSeriesPoint>> GetTimeSeriesAsync(
        TenantScope scope,
        TimeSeriesQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of the pages traffic went to over a window, busiest first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, how many pages to return, and how many to pass over.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SitePages> GetSitePagesAsync(
        TenantScope scope,
        SitePagesQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of the places traffic came from over a window, busiest first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the grouping, and which slice of the list to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SiteLocations> GetSiteLocationsAsync(
        TenantScope scope,
        SiteLocationsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of where a window's visitors came from, busiest first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the grouping, and which slice of the list to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SiteSources> GetSiteSourcesAsync(
        TenantScope scope,
        SiteSourcesQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns the crawlers among a window's visitors, busiest first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One row per verdict, crawler name and confirming company the window held.</returns>
    Task<IReadOnlyList<SiteSourceCrawlerRow>> GetSiteSourceCrawlersAsync(
        TenantScope scope,
        SiteSourceCrawlersQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of what a site's visitors operated, most pressed first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the grouping, and which slice of the list to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SiteActions> GetSiteActionsAsync(
        TenantScope scope,
        SiteActionsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns how many of a site's audience were on each kind of device.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to count over.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One row per kind of device that was seen, commonest first.</returns>
    Task<IReadOnlyList<SiteDeviceKindRow>> GetSiteDeviceKindsAsync(
        TenantScope scope,
        SiteDeviceKindsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of the software a site's audience used, commonest first.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the grouping, and which slice of the list to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SiteSoftware> GetSiteSoftwareAsync(
        TenantScope scope,
        SiteSoftwareQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns how a site's pages were read over a window.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to count over.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The figures, with how much of the window they could be taken from.</returns>
    Task<SiteEngagement> GetSiteEngagementAsync(
        TenantScope scope,
        SiteEngagementQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of a site's pages ranked by how they were read.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the ranking, and which slice of the list to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SitePageEngagement> GetSitePageEngagementAsync(
        TenantScope scope,
        SitePageEngagementQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns how a window's finished visits were shaped.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, and what counts as one visit.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The totals.</returns>
    Task<SiteVisitShape> GetSiteVisitShapeAsync(
        TenantScope scope,
        SiteVisitShapeQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one slice of the pages a window's visits began or ended on.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, which end of a visit to count, and which slice to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The slice, with the figures the whole window gives it its meaning against.</returns>
    Task<SiteVisitFlow> GetSiteVisitFlowAsync(
        TenantScope scope,
        SiteVisitFlowQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns what one visit was, and what it did.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">Which visit, and how many steps to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The steps, oldest first, and the account of who the visit was. Empty, and knowing nothing,
    /// where the identity names no visit on this site.
    /// </returns>
    Task<VisitJourney> GetSiteVisitJourneyAsync(
        TenantScope scope,
        SiteVisitJourneyQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns judged visits grouped by what generated them.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to group over.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One row per category and evidence strength, busiest first.</returns>
    Task<IReadOnlyList<TrafficBreakdownRow>> GetTrafficBreakdownAsync(
        TenantScope scope,
        TrafficBreakdownQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns judged visits counted by what generated them, bucket by bucket.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to count over, and how finely to cut it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Every bucket in the window, and one entry per category the window held.</returns>
    Task<TrafficSeries> GetTrafficSeriesAsync(
        TenantScope scope,
        TrafficSeriesQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns the judged visits AI crawlers made, by who made them.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to count over.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One row per company, crawler name and purpose the window held, busiest first.</returns>
    Task<IReadOnlyList<AiCrawlerVisitsRow>> GetAiCrawlerVisitsAsync(
        TenantScope scope,
        AiCrawlerVisitsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns a website's whole record, month by month, with what was kept of each finished month.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The moment to read the record at, and who the kept figures are about.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The record.</returns>
    Task<KeptMonths> GetKeptMonthsAsync(
        TenantScope scope,
        KeptMonthsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the pages delivered at each of a website's posts over a window, counted from its reports.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the paths, and who the pages were delivered to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Each path a page was delivered at, in ordinal order; the others are left out.</returns>
    Task<ImmutableArray<PathViews>> GetPostViewsAsync(
        TenantScope scope,
        PostViewsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the months a website's posts were kept for.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The moment to read them at.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The first of each month, oldest first.</returns>
    Task<ImmutableArray<DateOnly>> GetKeptPostMonthsAsync(
        TenantScope scope,
        KeptPostMonthsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the pages delivered at each path kept for a website's posts, added up over the months
    /// kept before a month.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The month to stop before, and who the pages were delivered to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Each path a page was delivered at, in ordinal order; the others are left out.</returns>
    Task<ImmutableArray<PathViews>> GetKeptPostViewsAsync(
        TenantScope scope,
        KeptPostViewsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns one post's page views bucketed over time.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, the bucket size, the post's paths and who the pages were delivered to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The buckets, in ascending time order, with empty buckets present and zeroed.</returns>
    Task<IReadOnlyList<TimeSeriesPoint>> GetPostSeriesAsync(
        TenantScope scope,
        PostSeriesQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns every month a website's posts were kept for, with what one post was read in each.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The moment to read them at, the post's paths, and who the pages were delivered to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Each month, oldest first, as its newest count.</returns>
    Task<ImmutableArray<KeptMonthOfPost>> GetKeptMonthsOfPostAsync(
        TenantScope scope,
        KeptMonthsOfPostQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the months a website's busiest pages were kept for, and whether each left any page out.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The moment to read them at.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Each month, oldest first, as its newest count.</returns>
    Task<ImmutableArray<MonthOfPages>> GetKeptPageMonthsAsync(
        TenantScope scope,
        KeptPageMonthsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns one slice of every page of a website, with its views across the website's whole record.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">Where views begin to be counted from the reports, the words searched for, the slice, and who the pages were delivered to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The slice, most viewed first, with how many pages match and how often the most viewed of them was
    /// viewed — both across every slice.
    /// </returns>
    Task<AllPagesSlice> GetAllPagesAsync(
        TenantScope scope,
        AllPagesQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns individual judged visits, each with the evidence behind its verdict and what the
    /// visit itself was.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, and which slice of it to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The slice, newest first, each visit carrying what it was, and how many visits the window
    /// holds altogether.
    /// </returns>
    Task<JudgedSessions> GetJudgedSessionsAsync(
        TenantScope scope,
        JudgedSessionsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns what each detail of a window's judged visits held.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window to describe.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The commonest values each detail held, counted per visit, busiest first. A detail holds
    /// nothing where the window has no judged visits, or where the activity behind them has already
    /// aged out of the telemetry store.
    /// </returns>
    Task<VisitFacets> GetSiteVisitFacetsAsync(
        TenantScope scope,
        SiteVisitFacetsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns the advertising campaigns a window's judged visits arrived from.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The window, and how many campaigns to carry back.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The busiest campaigns, each with its visits by what they were concluded to be, and the visits
    /// no advert brought counted the same way. Both are empty where the window holds no judged visit
    /// whose activity is still in the telemetry store.
    /// </returns>
    Task<SiteCampaigns> GetSiteCampaignsAsync(
        TenantScope scope,
        SiteCampaignsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns everyone seen on a site in the last stretch of minutes.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The stretch of minutes, and how many visitors to carry back.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The visitors, the one most recently active first, how many there were altogether and how many
    /// of them each kind of site sent — both counted over the whole window and therefore right even
    /// when the list was cut short.
    /// </returns>
    Task<LiveVisitors> GetSiteLiveVisitorsAsync(
        TenantScope scope,
        SiteLiveVisitorsQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns how much of a site was read in each minute of the last stretch of them.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The stretch of minutes, and the site's own address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// Every minute the window covers, oldest first, including the empty ones, each with how many of
    /// its pages went to the visitors each kind of site sent.
    /// </returns>
    Task<IReadOnlyList<LiveMinute>> GetSiteLiveActivityAsync(
        TenantScope scope,
        SiteLiveActivityQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the pages visitors are on in the last stretch of minutes, the one holding most first.
    /// </summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The stretch of minutes, and how many pages to carry back.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The pages, and how many visitors stand on each. Every visitor the reading of who is here
    /// lists stands on exactly one of them, so across every page they add up to the visitors seen.
    /// </returns>
    Task<IReadOnlyList<LivePage>> GetSiteLivePagesAsync(
        TenantScope scope,
        SiteLivePagesQuery query,
        CancellationToken cancellationToken);

    /// <summary>Returns what one visitor has done in the last stretch of minutes.</summary>
    /// <param name="scope">Proof the caller may read this site.</param>
    /// <param name="query">The stretch of minutes, whose activity, and how many steps to carry back.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The steps, oldest first. Empty where the key names nobody the window holds — including a
    /// visitor who has since left it, which is a visitor who has gone rather than a failure.
    /// </returns>
    Task<IReadOnlyList<VisitStep>> GetSiteLiveTrailAsync(
        TenantScope scope,
        SiteLiveTrailQuery query,
        CancellationToken cancellationToken);
}

/// <summary>
/// One month a website's posts were kept for, and what one post was read in it.
/// </summary>
/// <remarks>
/// A month keeps the paths of the posts the website listed when it was counted, and of those only the
/// paths somebody read. So a month without the post's paths says nothing at all where it was counted
/// before the post was listed, and says nobody read it where it was counted afterwards.
/// </remarks>
/// <param name="Month">The first of the month, on the calendar it was counted on.</param>
/// <param name="PageViews">
/// Pages delivered at the post's paths in the month's newest count, to whoever the question is about;
/// nought where none of them is among the paths it kept.
/// </param>
/// <param name="Named">Whether the count kept any of the post's paths.</param>
/// <param name="CountedAt">When that count was taken.</param>
/// <param name="Counted">The stretch it was counted over, in the zone it was counted in.</param>
/// <param name="JudgedTo">How far judging had reached when it was counted, no further than the month.</param>
public sealed record KeptMonthOfPost(
    DateOnly Month,
    long PageViews,
    bool Named,
    DateTimeOffset CountedAt,
    TimeRange Counted,
    DateTimeOffset JudgedTo);

/// <summary>
/// One month a website's busiest pages were kept for, and whether it left any page out.
/// </summary>
/// <remarks>
/// A month keeps only its busiest pages, so a page viewed rarely in it may have views the month did not
/// keep. Whether it did is said for everybody and for the people apart, since a page left out that no
/// person was delivered changes nothing that is counted for people.
/// </remarks>
/// <param name="Month">The first of the month, on the calendar it was counted on.</param>
/// <param name="LeftOut">Whether the month left out any page that was delivered to anybody.</param>
/// <param name="PeopleLeftOut">Whether it left out any page that was delivered in a visit judged to be a person.</param>
public readonly record struct MonthOfPages(DateOnly Month, bool LeftOut, bool PeopleLeftOut)
{
    /// <summary>Whether the month left out any page delivered to whoever a question is about.</summary>
    /// <param name="population">Who the question is about.</param>
    /// <returns><see langword="true"/> where it did.</returns>
    public bool LeftOutFor(Population population) => population == Population.People ? PeopleLeftOut : LeftOut;
}

/// <summary>
/// One slice of every page of a website.
/// </summary>
/// <param name="Matching">How many pages match, across every slice: every page viewed where nothing was searched for.</param>
/// <param name="MostPageViews">
/// Pages delivered at the most viewed page that matches, whatever the slice, so every slice can be drawn to
/// one scale; nought where none matches.
/// </param>
/// <param name="Shown">
/// The slice, most viewed first: nothing where it begins past the end, or past the
/// <see cref="AllPagesQuery.MostListed"/> most viewed.
/// </param>
public sealed record AllPagesSlice(long Matching, long MostPageViews, ImmutableArray<PathViews> Shown);

/// <summary>
/// One slice of a window's judged visits, newest first.
/// </summary>
/// <remarks>
/// The total is counted across the whole window rather than over the slice, so a list can say how
/// far through it somebody is and stop when there is genuinely nothing left rather than when a
/// screenful runs out.
/// </remarks>
/// <param name="TotalVisits">How many judged visits the window holds, across every slice.</param>
/// <param name="Visits">The slice, newest first.</param>
public sealed record JudgedSessions(long TotalVisits, ImmutableArray<JudgedSession> Visits);

/// <summary>
/// One group of visits that reached the same conclusion with the same weight behind it.
/// </summary>
/// <remarks>
/// Category and strength are reported together rather than summed across strengths, because a
/// hundred visits called a crawler on weak evidence is a different statement from a hundred
/// called one on strong evidence, and collapsing the two would hide exactly the distinction this
/// product exists to make.
/// </remarks>
/// <param name="Category">What the engine concluded generated these visits.</param>
/// <param name="Strength">How much weight stood behind that conclusion.</param>
/// <param name="Sessions">How many visits fell into the group.</param>
/// <param name="PageViews">How many pages those visits asked for between them.</param>
public readonly record struct TrafficBreakdownRow(
    TrafficCategory Category,
    EvidenceStrength Strength,
    long Sessions,
    long PageViews);

/// <summary>
/// The visits one AI crawler made in a window, as the verdicts on them name it.
/// </summary>
/// <remarks>
/// The crawler's name and purpose are the catalogue's own spellings, carried by the verdict, and
/// never text the visitor wrote: a visit that called itself by a name the catalogue has no entry
/// for is not an AI crawler's visit at all.
/// </remarks>
/// <param name="Confirmed">Whether its company confirmed these visits as its own crawler's.</param>
/// <param name="Operator">The company that confirmed them, or empty where none did.</param>
/// <param name="Crawler">The crawler name the visits gave.</param>
/// <param name="Purpose">What that crawler is for, in the spelling a verdict stores it in.</param>
/// <param name="Sessions">How many visits.</param>
/// <param name="PageViews">How many pages those visits asked for.</param>
public readonly record struct AiCrawlerVisitsRow(
    bool Confirmed,
    string Operator,
    string Crawler,
    string Purpose,
    long Sessions,
    long PageViews);

/// <summary>
/// What generated a window's judged visits, bucket by bucket.
/// </summary>
/// <remarks>
/// Written as a table rather than as a list of its own cells. Every group's arrays are as long as
/// <paramref name="Buckets"/> and hold their counts in the same order, so a reader indexes rather
/// than joins — and a category the window never held is absent altogether rather than present as a
/// row of zeroes.
/// </remarks>
/// <param name="Buckets">Where each bucket in the window begins, oldest first.</param>
/// <param name="Groups">One entry per category the window held.</param>
public sealed record TrafficSeries(
    ImmutableArray<DateTimeOffset> Buckets,
    ImmutableArray<TrafficSeriesGroup> Groups);

/// <summary>
/// One category's counts across every bucket of a window.
/// </summary>
/// <param name="Category">What the engine concluded generated these visits.</param>
/// <param name="Sessions">How many visits began in each bucket.</param>
/// <param name="PageViews">How many pages those visits asked for, bucket by bucket.</param>
public sealed record TrafficSeriesGroup(
    TrafficCategory Category,
    ImmutableArray<long> Sessions,
    ImmutableArray<long> PageViews);

/// <summary>
/// One judged visit, as it is read back for display.
/// </summary>
public sealed record JudgedSession
{
    /// <summary>Identity of the visit, derived from the visitor key and when the visit began.</summary>
    public required string SessionKey { get; init; }

    /// <summary>When the visit began.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the last activity on it was seen.</summary>
    public required DateTimeOffset EndedAt { get; init; }

    /// <summary>How many pages the visit asked for.</summary>
    public required int PageCount { get; init; }

    /// <summary>Which capture surfaces saw it.</summary>
    public required ImmutableArray<IngestSurface> Surfaces { get; init; }

    /// <summary>The conclusion, with the evidence for and against it.</summary>
    public required ClassificationVerdict Verdict { get; init; }

    /// <summary>
    /// What the visit was — where it was sent from, where it was, whose network it came over and
    /// what it was read with — rebuilt from the activity behind the verdict on the same terms as the
    /// account a visit gives of itself when opened. <see cref="VisitContext.Nothing"/> where that
    /// activity has aged out of the store.
    /// </summary>
    public required VisitContext Context { get; init; }

    /// <summary>
    /// The page the visit began on, exactly as it was asked for — the value a list narrowed to the
    /// visits that landed on a page keeps it by, so a row and the filter beside it name one page
    /// one way. Written by whoever made the request, so it is data everywhere it travels and never
    /// anything else. Empty where no page was recorded, which is what a visit whose activity has
    /// aged out of the store holds.
    /// </summary>
    public required string EntryPath { get; init; }
}

/// <summary>
/// What each detail of a period's judged visits held, and how many visits held each value.
/// </summary>
/// <remarks>
/// <para>
/// A list per detail rather than one list of rows carrying the detail's name, because two of the
/// nine are members of this product's own closed vocabularies and the other seven are whatever the
/// store holds. One list would have to give that distinction up, and give it up exactly where a
/// screen has to know whether it may translate a value or must print it as it found it.
/// </para>
/// <para>
/// A detail holding nothing is an empty list, which is an answer rather than a gap: a period whose
/// visitors all arrived by typing the address genuinely has no sending sites to offer.
/// </para>
/// </remarks>
public sealed record VisitFacets
{
    /// <summary>A period that offers nothing, which is what one holding no judged visits holds.</summary>
    public static VisitFacets Nothing { get; } = new();

    /// <summary>Kinds of device, commonest first.</summary>
    /// <remarks>
    /// What nothing established reads as <see cref="DeviceClass.Unknown"/>, which is the same
    /// answer a single visit gives when nothing said what it was on.
    /// </remarks>
    public ImmutableArray<VisitDetailCount<DeviceClass>> Devices { get; init; } = [];

    /// <summary>Kinds of place the visits were sent by.</summary>
    /// <remarks>
    /// What nothing established reads as <see cref="SourceChannel.Direct"/>, which is not "nobody
    /// sent them" but "nothing said who did".
    /// </remarks>
    public ImmutableArray<VisitDetailCount<SourceChannel>> SourceKinds { get; init; } = [];

    /// <summary>Browsers the visits were made with.</summary>
    public ImmutableArray<VisitDetailCount<string>> Browsers { get; init; } = [];

    /// <summary>The systems those browsers were running on.</summary>
    public ImmutableArray<VisitDetailCount<string>> OperatingSystems { get; init; } = [];

    /// <summary>Countries the visits arrived from, as two-letter codes.</summary>
    public ImmutableArray<VisitDetailCount<string>> Countries { get; init; } = [];

    /// <summary>Towns within them.</summary>
    public ImmutableArray<VisitDetailCount<string>> Towns { get; init; } = [];

    /// <summary>Who runs the networks the visits arrived over.</summary>
    public ImmutableArray<VisitDetailCount<string>> Networks { get; init; } = [];

    /// <summary>The sites that sent the visits.</summary>
    public ImmutableArray<VisitDetailCount<string>> Sources { get; init; } = [];

    /// <summary>The pages the visits began on.</summary>
    public ImmutableArray<VisitDetailCount<string>> EntryPages { get; init; } = [];
}

/// <summary>
/// One value a detail held, and how many of a period's judged visits held it.
/// </summary>
/// <remarks>
/// Counted per visit rather than per report, because a visit is what the list this narrows is made
/// of — a value offered as four hundred that handed back ninety would be a promise the product
/// could not keep. Among the free-text details an empty value is a value rather than a gap: it is
/// what the store holds where nothing could be established, so it counts the visits nothing is
/// known about.
/// </remarks>
/// <typeparam name="T">How the value is spelled: a member of a closed set, or free text.</typeparam>
/// <param name="Value">The value.</param>
/// <param name="Visits">How many of the period's judged visits held it.</param>
public readonly record struct VisitDetailCount<T>(T Value, long Visits);

/// <summary>
/// The advertising campaigns a window's judged visits arrived from, and the visits no advert
/// brought.
/// </summary>
/// <remarks>
/// The visits no advert brought sit beside the list rather than on it, because they are not a
/// campaign: they are everything else the window held, and what share of it advertising brought is
/// the first question asked of the list.
/// </remarks>
/// <param name="Campaigns">The busiest campaigns, busiest first.</param>
/// <param name="Unattributed">The visits no advert brought, by what they were concluded to be.</param>
public sealed record SiteCampaigns(
    ImmutableArray<CampaignVisits> Campaigns,
    ImmutableArray<CategoryVisits> Unattributed)
{
    /// <summary>A window that holds no judged visits.</summary>
    public static SiteCampaigns Nothing { get; } = new([], []);
}

/// <summary>
/// One campaign, and the visits it brought by what they were concluded to be.
/// </summary>
/// <param name="Campaign">The campaign, as the addresses its visits arrived at named it.</param>
/// <param name="Verdicts">Its visits, one entry per conclusion any of them reached.</param>
public sealed record CampaignVisits(Campaign Campaign, ImmutableArray<CategoryVisits> Verdicts);

/// <summary>
/// How many visits reached one conclusion.
/// </summary>
/// <remarks>
/// Counted by category alone, without the weight behind each conclusion: the question asked of a
/// campaign is whether it brought people or machinery, and the weight behind a conclusion belongs
/// to the visit it was reached about, where the list of visits shows it.
/// </remarks>
/// <param name="Category">What the engine concluded generated the visits.</param>
/// <param name="Visits">How many visits it concluded that of.</param>
public readonly record struct CategoryVisits(TrafficCategory Category, long Visits);

/// <summary>
/// Headline totals for a site over a window.
/// </summary>
/// <param name="PageViews">Page views observed.</param>
/// <param name="Visitors">
/// Distinct visitor keys observed. Because the key rotates daily, a window longer than a day
/// counts a returning visitor once per day rather than once overall — which is stated in the
/// UI rather than quietly presented as a unique-people count.
/// </param>
/// <param name="Events">Total events of every kind, including engagement and exit reports.</param>
public readonly record struct OverviewResult(long PageViews, long Visitors, long Events);

/// <summary>
/// One bucket of a time series.
/// </summary>
/// <param name="BucketStart">Inclusive start of the bucket.</param>
/// <param name="Value">The metric's value within the bucket.</param>
public readonly record struct TimeSeriesPoint(DateTimeOffset BucketStart, long Value);

/// <summary>
/// One slice of the pages traffic went to over a window.
/// </summary>
/// <remarks>
/// The three figures beside the rows all describe the whole window rather than the slice, because
/// a slice on its own says nothing: a row is only worth reading against everything it was drawn
/// from. They are computed before the slice is taken, so they do not change as somebody moves
/// through the list.
/// </remarks>
/// <param name="TotalPageViews">
/// Pages delivered across the whole window, counting every address this slice does not contain.
/// Every share is taken against this, so ten rows from a site with a thousand addresses do not
/// add up to the whole of its traffic.
/// </param>
/// <param name="TotalPaths">
/// How many addresses had traffic in the window. What tells a caller how much of the list is
/// still ahead of them.
/// </param>
/// <param name="MostPageViews">
/// Pages delivered at the single busiest address. A bar drawn against this stays the same length
/// for the same figure wherever in the list it appears; drawn against whatever happened to be
/// busiest in one slice, every slice would start with a full bar.
/// </param>
/// <param name="Pages">The slice, busiest first.</param>
public sealed record SitePages(
    long TotalPageViews,
    long TotalPaths,
    long MostPageViews,
    ImmutableArray<SitePageRow> Pages);

/// <summary>
/// One page and how much of a window's traffic went to it.
/// </summary>
/// <param name="Path">
/// Path of the page, exactly as it was asked for. Written by whoever made the request, so it is
/// data everywhere it travels and never anything else.
/// </param>
/// <param name="PageViews">Pages delivered at this path.</param>
/// <param name="Visitors">Distinct visitor keys that asked for it, on the same daily terms as the headline count.</param>
public readonly record struct SitePageRow(string Path, long PageViews, long Visitors);

/// <summary>
/// One slice of what a window's visitors operated, and what the whole window makes of it.
/// </summary>
/// <param name="TotalPresses">Presses across the whole window, which every share is taken against.</param>
/// <param name="TotalControls">How many distinct rows the window holds, so a reader knows how far the list runs.</param>
/// <param name="MostPresses">Presses at the most pressed row, which every bar is drawn against.</param>
/// <param name="Controls">The slice itself, most pressed first.</param>
public sealed record SiteActions(
    long TotalPresses,
    long TotalControls,
    long MostPresses,
    ImmutableArray<SiteActionRow> Controls);

/// <summary>
/// One thing a window's visitors operated, and how often.
/// </summary>
/// <param name="Name">
/// What the row is called: the control's own name under <see cref="ActionGrouping.Control"/>, and
/// the host a press led to under <see cref="ActionGrouping.Destination"/>. Read from the page — the
/// words on a control can be a visitor's own — so it is data everywhere it travels and never
/// anything else. Empty where no name was kept: the site gave its control none, it was a box
/// somebody writes in, or the name was removed from what was stored.
/// </param>
/// <param name="Control">
/// What sort of thing it was. Always <see cref="ControlKind.Unknown"/> under
/// <see cref="ActionGrouping.Destination"/>, where the row is a place rather than a control.
/// </param>
/// <param name="Presses">How many times it was operated.</param>
/// <param name="Visitors">How many distinct visitors operated it.</param>
public readonly record struct SiteActionRow(
    string Name,
    ControlKind Control,
    long Presses,
    long Visitors);


/// <summary>
/// One slice of the places traffic came from over a window.
/// </summary>
/// <remarks>
/// The figures beside the rows describe the whole window rather than the slice, on the same terms
/// and for the same reason as <see cref="SitePages"/>.
/// </remarks>
/// <param name="TotalVisitors">
/// Visitors across the whole window, including those in places this slice does not contain and
/// those whose place could not be established. Every share is taken against this, so a country
/// showing a small share on a site whose traffic is mostly unresolved is telling the truth.
/// </param>
/// <param name="TotalPlaces">
/// How many places had traffic in the window, counting the unresolved group as one of them.
/// </param>
/// <param name="MostVisitors">
/// Visitors in the single busiest place, so a bar means the same thing wherever in the list it
/// appears.
/// </param>
/// <param name="Places">The slice, busiest first.</param>
public sealed record SiteLocations(
    long TotalVisitors,
    long TotalPlaces,
    long MostVisitors,
    ImmutableArray<SiteLocationRow> Places);

/// <summary>
/// One place and how much of a window's audience was there.
/// </summary>
/// <param name="Place">
/// The country's two-letter code, or the town's name, depending on how the list was grouped.
/// Empty when the address resolved to nothing — which is a place on the list rather than a row to
/// be dropped, because a site whose traffic is largely unresolved should be able to see that.
/// </param>
/// <param name="CountryCode">
/// The country this row is in. The same as <paramref name="Place"/> on a country list, and what
/// tells a town apart from the identically-named town in another country on a town list.
/// </param>
/// <param name="Visitors">Distinct visitors, on the same daily terms as the headline count.</param>
/// <param name="PageViews">Pages those visitors were delivered.</param>
public readonly record struct SiteLocationRow(
    string Place,
    string CountryCode,
    long Visitors,
    long PageViews);

/// <summary>
/// One slice of where a window's visitors came from, with the whole window's figures.
/// </summary>
/// <param name="TotalVisitors">Visitors across every source in the window, not only this slice.</param>
/// <param name="TotalSources">How many sources the window holds, so a slice can say what it is part of.</param>
/// <param name="MostVisitors">The busiest source's count, which every bar on the list is drawn against.</param>
/// <param name="Sources">The slice itself, busiest first.</param>
public sealed record SiteSources(
    long TotalVisitors,
    long TotalSources,
    long MostVisitors,
    ImmutableArray<SiteSourceRow> Sources);

/// <summary>
/// One source and how many of a window's visitors it sent.
/// </summary>
/// <param name="Source">
/// What the row stands for, depending on how the list was grouped: a kind of source, the name of
/// the site that sent the visitors, or one address that site sent them from. Empty when the
/// arrival named nowhere, which is a row on the list rather than one to be dropped, and on the
/// row of crawlers.
/// </param>
/// <param name="Site">
/// The sending site's name on its own, and empty on a list of kinds. The same as
/// <paramref name="Source"/> on a list of sites, and what a list of addresses is narrowed by.
/// </param>
/// <param name="Visitors">Distinct visitors, on the same daily terms as the headline count.</param>
/// <param name="PageViews">Pages those visitors went on to be delivered.</param>
/// <param name="Addresses">
/// How many different addresses those visitors were sent from, and none for visitors nothing
/// sent.
/// </param>
/// <param name="OnlyAddress">
/// That address where there was exactly one, and otherwise empty. What lets a row whose name is
/// not its address say where its visitors came from without being opened.
/// </param>
/// <param name="Crawlers">
/// Whether the row stands for the visitors the engine concluded were crawlers, counted as what
/// they were rather than by where they said they came from. Only ever on a list about everybody.
/// </param>
public readonly record struct SiteSourceRow(
    string Source,
    string Site,
    long Visitors,
    long PageViews,
    long Addresses,
    string OnlyAddress,
    bool Crawlers);

/// <summary>
/// The crawlers of one kind that went by one name, among a window's visitors.
/// </summary>
/// <param name="Category">What the engine concluded these visitors were.</param>
/// <param name="Crawler">
/// The name they gave, in the catalogue's own spelling, or empty where they gave none the catalogue
/// knows.
/// </param>
/// <param name="Operator">
/// The company that confirmed them as its own crawlers, or empty where nothing did.
/// </param>
/// <param name="Visitors">How many visitors.</param>
/// <param name="PageViews">How many pages they opened.</param>
public readonly record struct SiteSourceCrawlerRow(
    TrafficCategory Category,
    string Crawler,
    string Operator,
    long Visitors,
    long PageViews);

/// <summary>
/// One kind of device and how much of a window's audience was on it.
/// </summary>
/// <remarks>
/// Typed rather than named, because the kinds are a closed set the engine decides between. The
/// unresolved group is <see cref="DeviceClass.Unknown"/> and is a row like any other: much of what
/// reaches a website is not a device at all, and a list that hid that would be describing a
/// different audience from the one that was there.
/// </remarks>
/// <param name="Device">Which kind of device.</param>
/// <param name="Visitors">Distinct visitors, on the same daily terms as the headline count.</param>
/// <param name="PageViews">Pages those visitors were delivered.</param>
public readonly record struct SiteDeviceKindRow(DeviceClass Device, long Visitors, long PageViews);

/// <summary>
/// One slice of the software a window's audience used.
/// </summary>
/// <remarks>
/// The figures beside the rows describe the whole window rather than the slice, on the same terms
/// and for the same reason as <see cref="SitePages"/>.
/// </remarks>
/// <param name="TotalVisitors">
/// Visitors across the whole window, including those outside this slice and those whose software
/// could not be established. Every share is taken against this.
/// </param>
/// <param name="TotalNames">How many distinct names the window holds, counting the unresolved group as one.</param>
/// <param name="MostVisitors">
/// Visitors on the single commonest name, so a bar means the same thing wherever in the list it
/// appears.
/// </param>
/// <param name="Names">The slice, commonest first.</param>
public sealed record SiteSoftware(
    long TotalVisitors,
    long TotalNames,
    long MostVisitors,
    ImmutableArray<SiteSoftwareRow> Names);

/// <summary>
/// One piece of software and how much of a window's audience used it.
/// </summary>
/// <param name="Name">
/// The browser family or the operating system, as the engine's own catalogue spells it — never as
/// the client wrote it. Empty when nothing could be established.
/// </param>
/// <param name="Visitors">Distinct visitors, on the same daily terms as the headline count.</param>
/// <param name="PageViews">Pages those visitors were delivered.</param>
public readonly record struct SiteSoftwareRow(string Name, long Visitors, long PageViews);

/// <summary>
/// How a window's pages were read, across a whole site.
/// </summary>
/// <remarks>
/// A <em>reading</em> is one visitor on one page. A page reports its progress repeatedly while it
/// is open and every report carries a running total, so the largest report is what that reading
/// came to and the reading is counted once.
/// </remarks>
/// <param name="TotalReadings">
/// Readings in the window, whether or not anything about them could be measured. What
/// <paramref name="MeasuredReadings"/> is read against, so that a site measured only from its own
/// server reads as unmeasured rather than as unengaged.
/// </param>
/// <param name="MeasuredReadings">
/// Readings a browser reported progress for. Every other figure here is taken over these and only
/// these, because the remainder are readings nobody was watching rather than readings where nobody
/// did anything.
/// </param>
/// <param name="MedianEngagedMs">
/// The middle reading's attention, in milliseconds — time the page was on screen rather than merely
/// open. The middle rather than the mean, because a handful of very long readings would otherwise
/// describe an audience nobody in it resembles. Nought when nothing could be measured.
/// </param>
/// <param name="InteractedReadings">Measured readings where a pointer or a key was used at all.</param>
/// <param name="Reach">How far down the page those readings got.</param>
public sealed record SiteEngagement(
    long TotalReadings,
    long MeasuredReadings,
    int MedianEngagedMs,
    long InteractedReadings,
    ScrollReach Reach);

/// <summary>
/// How far down a page a window's readings got, in quarters.
/// </summary>
/// <remarks>
/// Quarters rather than a finer division because the depth itself is an estimate: it is measured
/// against the document's height at the moment the reader stopped, and a page whose images arrive
/// late is a different height a second later. Four bands say what a quarter-percentage point
/// cannot pretend to.
/// </remarks>
/// <param name="Top">Readings that got less than a quarter of the way down.</param>
/// <param name="Quarter">Readings that reached a quarter but not half.</param>
/// <param name="Half">Readings that reached half but not three-quarters.</param>
/// <param name="Whole">Readings that reached three-quarters or more.</param>
public readonly record struct ScrollReach(long Top, long Quarter, long Half, long Whole);

/// <summary>
/// One slice of a site's pages ranked by how they were read.
/// </summary>
/// <param name="TotalPages">
/// How many pages in the window had at least one reading that could be measured. Pages nothing
/// could be measured on are not on the list at all, so this is smaller than the number of pages
/// that had traffic.
/// </param>
/// <param name="LongestMedianEngagedMs">
/// The largest middle attention any page in the window held, so a bar drawn against it means the
/// same thing wherever in the list it appears.
/// </param>
/// <param name="Pages">The slice, leading the chosen ranking first.</param>
public sealed record SitePageEngagement(
    long TotalPages,
    int LongestMedianEngagedMs,
    ImmutableArray<SitePageEngagementRow> Pages);

/// <summary>
/// One page and how it was read.
/// </summary>
/// <param name="Path">
/// Path of the page, exactly as it was asked for. Written by whoever made the request, so it is
/// data everywhere it travels and never anything else.
/// </param>
/// <param name="Readings">Readings of this page that could be measured.</param>
/// <param name="MedianEngagedMs">The middle reading's attention, in milliseconds.</param>
/// <param name="MedianScrollDepthPercent">How far down the middle reading got, as a percentage.</param>
/// <param name="InteractedReadings">Readings where a pointer or a key was used at all.</param>
public readonly record struct SitePageEngagementRow(
    string Path,
    long Readings,
    int MedianEngagedMs,
    int MedianScrollDepthPercent,
    long InteractedReadings);

/// <summary>
/// How a window's finished visits were shaped.
/// </summary>
/// <remarks>
/// Every figure is exact rather than sampled or estimated, and counts only visits that had
/// finished when the question was asked. A visit still under way has an unfinished page count, and
/// on a quiet site a handful of those would decide the answer on their own.
/// </remarks>
/// <param name="Visits">Finished visits that began in the window.</param>
/// <param name="SinglePageVisits">
/// How many of them asked for exactly one page. Reported as a count rather than as a rate, so the
/// share is taken against <paramref name="Visits"/> wherever it is shown and there is no second
/// number that could disagree with it.
/// </param>
/// <param name="PageViews">Pages those visits asked for between them.</param>
public readonly record struct SiteVisitShape(long Visits, long SinglePageVisits, long PageViews);

/// <summary>
/// One slice of the pages a window's visits began or ended on.
/// </summary>
/// <remarks>
/// The figures beside the rows describe the whole window rather than the slice, on the same terms
/// and for the same reason as <see cref="SitePages"/>.
/// </remarks>
/// <param name="TotalVisits">
/// Finished visits across the whole window, including those on pages this slice does not contain.
/// Every share is taken against this.
/// </param>
/// <param name="TotalPaths">How many distinct pages the window holds at this end of a visit.</param>
/// <param name="MostVisits">
/// Visits at the single commonest page, so a bar means the same thing wherever in the list it
/// appears.
/// </param>
/// <param name="Pages">The slice, commonest first.</param>
public sealed record SiteVisitFlow(
    long TotalVisits,
    long TotalPaths,
    long MostVisits,
    ImmutableArray<SiteVisitFlowRow> Pages);

/// <summary>
/// One page and how many visits began or ended on it.
/// </summary>
/// <param name="Path">
/// Path of the page, exactly as it was asked for. Written by whoever made the request, so it is
/// data everywhere it travels and never anything else.
/// </param>
/// <param name="Visits">Visits that began or ended there.</param>
public readonly record struct SiteVisitFlowRow(string Path, long Visits);

/// <summary>
/// One thing a visit did: arriving at a page, or operating a control on one.
/// </summary>
/// <remarks>
/// A page step is one arrival at one page, so a visitor who comes back to a page later in the same
/// visit produces two steps rather than one with the two readings added together. A press is a step
/// of its own — somebody who pressed the same button twice pressed it twice — and carries the page
/// it happened on so it can be read against the arrival above it.
/// </remarks>
/// <param name="At">When the step happened: the first report of an arrival, or the press itself.</param>
/// <param name="Path">
/// Path of the page, exactly as it was asked for. Written by whoever made the request, so it is
/// data everywhere it travels and never anything else.
/// </param>
/// <param name="StatusCode">
/// What the site answered with, where a reporter on the site's own server saw the request. Nothing
/// where only the browser reported the page: a tracker runs on a page that was delivered and has
/// nothing to say about one that was not.
/// </param>
/// <param name="EngagedMs">
/// How long the page was on screen, in milliseconds. Nothing where no browser
/// watched the step — which is a different statement from a reader who left immediately, and is
/// kept distinct all the way to the screen.
/// </param>
/// <param name="ScrollDepthPercent">How far down the page the reader got, on the same terms.</param>
/// <param name="Press">
/// The control that was operated, where this step is a press rather than an arrival. Nothing on an
/// arrival, which is what tells the two apart.
/// </param>
public readonly record struct VisitStep(
    DateTimeOffset At,
    string Path,
    int? StatusCode,
    int? EngagedMs,
    int? ScrollDepthPercent,
    VisitPress? Press);

/// <summary>
/// One visit: who it was, and what it did.
/// </summary>
/// <remarks>
/// The two halves are answered together because they are one question. A list of pages says what
/// happened and a verdict says what the engine made of it; neither says whether the reader came
/// from a search, where they were, or what they were reading on — and those are what turn a row on
/// a list into somebody a site's owner can picture.
/// </remarks>
/// <param name="Context">What can be said about the visitor, which may be nothing.</param>
/// <param name="Steps">What the visit did, oldest first.</param>
public sealed record VisitJourney(VisitContext Context, ImmutableArray<VisitStep> Steps)
{
    /// <summary>A visit nothing is known about, which is what an unknown identity answers with.</summary>
    public static VisitJourney None { get; } = new(VisitContext.Nothing, []);
}

/// <summary>
/// What can be said about the visitor behind one visit.
/// </summary>
/// <remarks>
/// <para>
/// Every field is empty rather than absent where nothing established it, and empty is a fact
/// this product states rather than hides: a site behind something that does not pass the visitor's
/// address along places nobody at all, and a visit only its own server saw carries no browser.
/// </para>
/// <para>
/// Each is settled as the earliest report of the visit that carried one. A visit watched by both a
/// tracker in the browser and a reporter on the site's own server holds reports that resolved
/// these and reports that did not, and taking the first that did is both correct and repeatable —
/// a panel that named a different browser on each reading would be a defect.
/// </para>
/// </remarks>
/// <param name="SendingSite">
/// The site that sent them, named from the catalogue where it is in it and left as its own address
/// where it is not. Empty where the browser named nowhere.
/// </param>
/// <param name="Channel">What kind of thing that was. <see cref="SourceChannel.Direct"/> where nothing said.</param>
/// <param name="CountryCode">Two-letter country code, or empty.</param>
/// <param name="Town">
/// Town or city, as the free geolocation data spells it, which is English. An estimate from the
/// visitor's network rather than a position from their device. Empty where nothing placed them.
/// </param>
/// <param name="NetworkOwner">Who runs the network the visit came over, or empty.</param>
/// <param name="Device">What sort of device it was, which is <see cref="DeviceClass.Unknown"/> where nothing said.</param>
/// <param name="Browser">What it was read with, or empty.</param>
/// <param name="OperatingSystem">What that was running on, or empty.</param>
public readonly record struct VisitContext(
    string SendingSite,
    SourceChannel Channel,
    string CountryCode,
    string Town,
    string NetworkOwner,
    DeviceClass Device,
    string Browser,
    string OperatingSystem)
{
    /// <summary>An account that establishes nothing, which is a correct answer rather than a gap.</summary>
    public static VisitContext Nothing { get; } =
        new(string.Empty, SourceChannel.Direct, string.Empty, string.Empty, string.Empty, DeviceClass.Unknown, string.Empty, string.Empty);
}

/// <summary>
/// One control a visitor operated, as it appears inside a visit.
/// </summary>
/// <param name="Name">
/// What the control said. Read from the page — the words on a control can be a visitor's own — so
/// it is data everywhere it travels and never anything else. Empty where no name was kept: the
/// site gave the control none, it was a box somebody writes in, or the name was removed from what
/// was stored.
/// </param>
/// <param name="Control">What sort of thing it was.</param>
/// <param name="Target">
/// Where it pointed: a path on the same site, a host alone for anywhere else, and nothing at all
/// for an address to write to or ring.
/// </param>
/// <param name="TargetKind">What sort of place <paramref name="Target"/> describes.</param>
public readonly record struct VisitPress(
    string Name,
    ControlKind Control,
    string? Target,
    TargetKind TargetKind);

/// <summary>
/// Everyone seen on a site in the last stretch of minutes.
/// </summary>
/// <remarks>
/// How many there were, and how each kind of site sent them, is counted over the whole window and the
/// list may be shorter than it, so a reading that had room for a hundred of two hundred visitors still
/// says two hundred rather than quietly reporting the size of its own answer.
/// </remarks>
/// <param name="VisitorsSeen">How many visitors opened a page during the window.</param>
/// <param name="Arrivals">How many of those each kind of site sent, counted over all of them.</param>
/// <param name="Visitors">The visitors, the one most recently active first.</param>
public sealed record LiveVisitors(int VisitorsSeen, LiveArrivals Arrivals, ImmutableArray<LiveVisitor> Visitors);

/// <summary>
/// How many of the visitors a reading of the present moment holds each kind of site sent.
/// </summary>
/// <remarks>
/// <para>
/// Counted over everybody the window holds rather than over the rows a reading had room for, and from
/// the very value each row's <see cref="VisitContext.Channel"/> is read from, so a figure here and the
/// rows naming what sent each visitor are one answer.
/// </para>
/// <para>
/// Not a breakdown of the visitors seen. Where nothing in the window named another site as having
/// sent somebody — they came straight here, or were already here when it opened — they are counted
/// under none of the four, because nothing having said who sent them is not a kind of site. And what
/// a referrer names is written by whoever sent the request, so a figure here says how visitors
/// arrived and never who they are.
/// </para>
/// </remarks>
/// <param name="Search">How many a search engine sent.</param>
/// <param name="Assistant">How many an AI assistant sent.</param>
/// <param name="Social">How many a social network sent.</param>
/// <param name="Link">How many a link on any other site sent, whether the catalogue names that site or not.</param>
public readonly record struct LiveArrivals(int Search, int Assistant, int Social, int Link)
{
    /// <summary>What a window nobody was sent to answers with.</summary>
    public static LiveArrivals None { get; } = new(0, 0, 0, 0);
}

/// <summary>
/// One visitor seen during the window, and everything known about their time in it.
/// </summary>
/// <remarks>
/// <para>
/// Two accounts of the same visitor, kept apart on purpose. <see cref="Evidence"/> is the closed
/// set the detection engine reasons about and nothing else may be added to it;
/// <see cref="Context"/> is what a reader is shown and the engine never sees. The split is the same
/// one the classifier works to, and it is what stops a detector reaching a conclusion from where
/// somebody lives.
/// </para>
/// <para>
/// <see cref="SeenArriving"/> belongs to the second account. It decides what a reader may be told
/// about where the visitor came from, and it never reaches <see cref="SessionEvidence"/>. What the
/// evidence says sent the visitor, <see cref="SessionEvidence.SentBy"/>, is read from the same
/// column as <see cref="VisitContext.Channel"/> and, like everything else in it, covers only the
/// window: a visitor whose arriving page fell before it opened reads as sent by nobody, and is weighed
/// as one that came straight in until their finished visit is judged, so a press there counts for
/// nothing, and a named row's band and which list a reason stands in can differ from the finished
/// visit's. A reason saying another site sent them can therefore come and go with where the window
/// starts — one more reason a live name rests only on observations that cannot be withdrawn.
/// </para>
/// <para>
/// The evidence is what the window holds rather than what the whole visit will eventually hold, so
/// a conclusion drawn from it is only safe to show where more evidence could not withdraw it. That
/// judgement is not made here.
/// </para>
/// </remarks>
/// <param name="VisitorKey">
/// The visitor's derived identity, after the two halves of the measurement have been folded onto
/// one key. It names a visitor rather than a person and rotates daily; it is a handle for asking a
/// second question about the same visitor, and is never shown.
/// </param>
/// <param name="Evidence">Everything the engine is allowed to reason about, over this window.</param>
/// <param name="Context">What can be said about the visitor to a reader, which may be nothing.</param>
/// <param name="SeenArriving">
/// Whether the window saw the visitor arrive, rather than only saw them already here. A window is
/// a stretch of minutes and not a visit, so somebody who arrived before it opened and is still
/// reading reaches it with no site named as having sent them, which is not the same thing as an
/// arrival that named none. Where this is false and <see cref="Context"/> names no sending site,
/// where they came from is unknown rather than nowhere.
/// </param>
/// <param name="CurrentPath">
/// The page the visitor was on most recently. Written by whoever is visiting the site, so it is
/// shown as text and never followed.
/// </param>
/// <param name="ConfirmedOperator">
/// The company that vouches for the address the visitor arrived from, or empty where none does.
/// Settled at ingest against what the company publishes about its own machines, so it is the one
/// thing here that cannot be withdrawn by anything the visitor does next.
/// </param>
/// <param name="AutonomousSystem">
/// The routing number of the network the visitor arrived over, or nought where nothing resolved
/// one. Carried beside the owner's name because the number outlives the names its holders trade
/// under, which is what makes it the thing to match on.
/// </param>
public readonly record struct LiveVisitor(
    string VisitorKey,
    SessionEvidence Evidence,
    VisitContext Context,
    bool SeenArriving,
    string CurrentPath,
    string ConfirmedOperator,
    long AutonomousSystem);

/// <summary>
/// One minute of a site's reading.
/// </summary>
/// <param name="Start">The minute began here, by the collector's own clock.</param>
/// <param name="PageViews">How many pages were delivered in it.</param>
/// <param name="SentBy">How many of those pages went to the visitors each kind of site sent.</param>
public readonly record struct LiveMinute(DateTimeOffset Start, long PageViews, LivePagesSentBy SentBy);

/// <summary>
/// How many of a minute's pages went to the visitors each kind of site sent.
/// </summary>
/// <remarks>
/// <para>
/// Each visitor is put under the kind of site <see cref="LiveArrivals"/> counts them under — the one
/// the earliest report in the window naming a sender named — so a minute kept to one kind holds the
/// pages of exactly the visitors that kind is counted for, and the minutes and the list kept to it
/// describe the same people (ADR 0082).
/// </para>
/// <para>
/// Not a breakdown of the minute. The pages of somebody nothing named a sender for, and of activity
/// carrying no visitor key, are under none of the four.
/// </para>
/// </remarks>
/// <param name="Search">Pages that went to visitors a search engine sent.</param>
/// <param name="Assistant">Pages that went to visitors an AI assistant sent.</param>
/// <param name="Social">Pages that went to visitors a social network sent.</param>
/// <param name="Link">Pages that went to visitors a link on any other site sent.</param>
public readonly record struct LivePagesSentBy(long Search, long Assistant, long Social, long Link);

/// <summary>
/// One page visitors are on.
/// </summary>
/// <param name="Path">
/// The address, as it was asked for. Written by whoever is visiting the site, so it is shown as
/// text and never followed.
/// </param>
/// <param name="Visitors">
/// How many visitors are on it — each visitor counted once, on the one page they are on.
/// </param>
public readonly record struct LivePage(string Path, long Visitors);

/// <summary>
/// A website's whole record, month by month.
/// </summary>
/// <param name="FirstReportDay">
/// The day the oldest report still held arrived on, on the website's calendar, or nothing where none
/// is held.
/// </param>
/// <param name="Months">
/// Every month from the first the website has a record of to the one running now, oldest first.
/// Empty where nothing of the website is held: never measured, or measured only in months that went
/// before any of them was kept.
/// </param>
public sealed record KeptMonths(DateOnly? FirstReportDay, ImmutableArray<RecordedMonth> Months)
{
    /// <summary>
    /// When this installation began keeping months, or nothing where that is not known.
    /// </summary>
    public DateTimeOffset? KeepingSince { get; init; }
}

/// <summary>
/// One month of a website's record.
/// </summary>
/// <param name="Month">The first of the month, on the website's calendar.</param>
/// <param name="Begins">The month's first instant, where the website is now.</param>
/// <param name="YearBegins">The first instant of the month's year, where the website is now.</param>
/// <param name="Ends">The first instant after the month, where the website is now.</param>
/// <param name="Kept">What was kept of it, or nothing where it never was.</param>
public sealed record RecordedMonth(
    DateOnly Month,
    DateTimeOffset Begins,
    DateTimeOffset YearBegins,
    DateTimeOffset Ends,
    KeptFigures? Kept);

/// <summary>
/// What was kept of one finished month, for the population asked about.
/// </summary>
/// <param name="Counted">The stretch the month was counted over, in the zone it was counted in.</param>
/// <param name="FirstDay">The website's first recorded day, where it fell in this month.</param>
/// <param name="DaysMeasured">How many of the month's days the website was measured on.</param>
/// <param name="Figures">The month's totals.</param>
/// <param name="Verdicts">How many visits of each kind began in the month.</param>
/// <param name="JudgedTo">How far judging had reached when it was counted, no further than the month.</param>
public sealed record KeptFigures(
    TimeRange Counted,
    DateOnly? FirstDay,
    int DaysMeasured,
    MonthFigures Figures,
    ImmutableArray<VerdictTally> Verdicts,
    DateTimeOffset JudgedTo);
