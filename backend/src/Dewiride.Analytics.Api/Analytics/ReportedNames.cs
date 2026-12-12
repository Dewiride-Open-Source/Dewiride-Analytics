using System.Collections.Frozen;
using Dewiride.Analytics.Application.Posts;
using Dewiride.Analytics.Classification;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Api.Analytics;

/// <summary>
/// What each closed set of values is called on the wire.
/// </summary>
/// <remarks>
/// <para>
/// Written out rather than derived from the members, on the same terms as the names the telemetry
/// store uses: this is a published contract that the dashboard and anybody else's integration read,
/// so renaming a member in C# must not be able to change it silently.
/// </para>
/// <para>
/// These are identifiers, not labels. Nothing here is ever shown to a reader — the dashboard looks
/// each one up in its message catalogue and renders the sentence in the reader's own language.
/// </para>
/// </remarks>
internal static class ReportedNames
{
    /// <summary>Wire name for each traffic category.</summary>
    public static FrozenDictionary<TrafficCategory, string> Categories { get; } =
        new Dictionary<TrafficCategory, string>
        {
            [TrafficCategory.InsufficientEvidence] = "insufficient-evidence",
            [TrafficCategory.LikelyHuman] = "likely-human",
            [TrafficCategory.KnownSearchCrawler] = "known-search-crawler",
            [TrafficCategory.KnownAiCrawler] = "known-ai-crawler",
            [TrafficCategory.SuspectedAiCrawler] = "suspected-ai-crawler",
            [TrafficCategory.KnownAutomatedService] = "known-automated-service",
            [TrafficCategory.BrowserAutomation] = "browser-automation",
            [TrafficCategory.GenericWebCrawler] = "generic-web-crawler",
            [TrafficCategory.ContentScraper] = "content-scraper",
            [TrafficCategory.MonitoringOrSynthetic] = "monitoring-or-synthetic",
            [TrafficCategory.SecurityScanner] = "security-scanner",
            [TrafficCategory.SuspiciousAutomation] = "suspicious-automation",
            [TrafficCategory.LikelyAnalyticsSpam] = "likely-analytics-spam",
            [TrafficCategory.Unknown] = "unknown",
        }.ToFrozenDictionary();

    /// <summary>
    /// Traffic category for each wire name.
    /// </summary>
    /// <remarks>
    /// The same table read backwards, for the one direction that takes a name from a caller: a
    /// request to narrow a list of visits to certain conclusions. Built from the table above rather
    /// than written out a second time, so what may be asked for is exactly what may be answered.
    /// </remarks>
    public static FrozenDictionary<string, TrafficCategory> CategoriesByName { get; } = Invert(Categories);

    /// <summary>Wire name for each evidence strength.</summary>
    public static FrozenDictionary<EvidenceStrength, string> Strengths { get; } =
        new Dictionary<EvidenceStrength, string>
        {
            [EvidenceStrength.None] = "none",
            [EvidenceStrength.Weak] = "weak",
            [EvidenceStrength.Moderate] = "moderate",
            [EvidenceStrength.Strong] = "strong",
            [EvidenceStrength.Verified] = "verified",
        }.ToFrozenDictionary();

    /// <summary>Evidence strength for each wire name.</summary>
    public static FrozenDictionary<string, EvidenceStrength> StrengthsByName { get; } = Invert(Strengths);

    /// <summary>Wire name for the direction a piece of evidence points.</summary>
    public static FrozenDictionary<SignalDirection, string> Directions { get; } =
        new Dictionary<SignalDirection, string>
        {
            [SignalDirection.TowardHuman] = "toward-human",
            [SignalDirection.Neutral] = "neutral",
            [SignalDirection.TowardAutomation] = "toward-automation",
        }.ToFrozenDictionary();

    /// <summary>
    /// Wire name for each kind of device.
    /// </summary>
    /// <remarks>
    /// <c>unknown</c> is reported like any other kind rather than left out. Much of what reaches a
    /// website is not a device at all, and an answer that quietly dropped those visits would
    /// describe a different audience from the one that was there.
    /// </remarks>
    public static FrozenDictionary<DeviceClass, string> Devices { get; } =
        new Dictionary<DeviceClass, string>
        {
            [DeviceClass.Unknown] = "unknown",
            [DeviceClass.Phone] = "phone",
            [DeviceClass.Tablet] = "tablet",
            [DeviceClass.Desktop] = "desktop",
            [DeviceClass.Other] = "other",
        }.ToFrozenDictionary();

    /// <summary>
    /// Kind of device for each wire name.
    /// </summary>
    /// <remarks>
    /// The same table read backwards, for the one direction that takes a name from a caller: a
    /// request to narrow a list of visits to what the visitors were on. Built from the table above
    /// rather than written out a second time, so what may be asked for is exactly what may be
    /// answered.
    /// </remarks>
    public static FrozenDictionary<string, DeviceClass> DevicesByName { get; } = Invert(Devices);

    /// <summary>
    /// Wire name for each kind of control a visitor operated.
    /// </summary>
    /// <remarks>
    /// <c>unknown</c> is reported like any other kind. A site may build a control out of anything
    /// it likes and describe it in terms this product does not recognise; the presses still
    /// happened, and leaving them out would report a quieter page than the one people used.
    /// </remarks>
    public static FrozenDictionary<ControlKind, string> Controls { get; } =
        new Dictionary<ControlKind, string>
        {
            [ControlKind.Unknown] = "unknown",
            [ControlKind.Link] = "link",
            [ControlKind.Button] = "button",
            [ControlKind.Field] = "field",
        }.ToFrozenDictionary();

    /// <summary>Wire name for each sort of place an operated control pointed at.</summary>
    public static FrozenDictionary<TargetKind, string> Targets { get; } =
        new Dictionary<TargetKind, string>
        {
            [TargetKind.None] = "none",
            [TargetKind.Internal] = "internal",
            [TargetKind.External] = "external",
            [TargetKind.Contact] = "contact",
        }.ToFrozenDictionary();

    /// <summary>
    /// Wire name for each capture surface.
    /// </summary>
    /// <remarks>
    /// The same spellings a server-side reporter names itself by, so one vocabulary covers both
    /// directions. The three that no reporter can declare are here as well, because they are
    /// reported back: a visit says which surfaces saw it, and the browser tracker is the commonest
    /// answer.
    /// </remarks>
    public static FrozenDictionary<IngestSurface, string> Surfaces { get; } =
        new Dictionary<IngestSurface, string>
        {
            [IngestSurface.Unknown] = "unknown",
            [IngestSurface.BrowserTracker] = "browser-tracker",
            [IngestSurface.NoScriptPixel] = "no-script-pixel",
            [IngestSurface.CloudflareWorker] = "cloudflare-worker",
            [IngestSurface.WordPressPlugin] = "wordpress-plugin",
            [IngestSurface.NetlifyEdge] = "netlify-edge",
            [IngestSurface.VercelEdge] = "vercel-edge",
            [IngestSurface.AspNetCoreMiddleware] = "aspnetcore-middleware",
            [IngestSurface.NextJsMiddleware] = "nextjs-middleware",
            [IngestSurface.LogImport] = "log-import",
            [IngestSurface.ServerSide] = "server-side",
        }.ToFrozenDictionary();

    /// <summary>Wire name for how reading a website's sitemap stands.</summary>
    public static FrozenDictionary<SitemapState, string> SitemapStates { get; } =
        new Dictionary<SitemapState, string>
        {
            [SitemapState.None] = "none",
            [SitemapState.Off] = "off",
            [SitemapState.Waiting] = "waiting",
            [SitemapState.Read] = "read",
            [SitemapState.PartlyRead] = "partly-read",
            [SitemapState.Failed] = "failed",
        }.ToFrozenDictionary();

    /// <summary>Wire name for what got in the way of reading a website's sitemap.</summary>
    public static FrozenDictionary<SitemapProblem, string> SitemapProblems { get; } =
        new Dictionary<SitemapProblem, string>
        {
            [SitemapProblem.Unreachable] = "unreachable",
            [SitemapProblem.NotFound] = "not-found",
            [SitemapProblem.TurnedAway] = "turned-away",
            [SitemapProblem.ServerError] = "server-error",
            [SitemapProblem.Insecure] = "insecure",
            [SitemapProblem.NotASitemap] = "not-a-sitemap",
            [SitemapProblem.TooLarge] = "too-large",
            [SitemapProblem.LeftTheWebsite] = "left-the-website",
            [SitemapProblem.TooManyRedirects] = "too-many-redirects",
            [SitemapProblem.PrivateAddress] = "private-address",
            [SitemapProblem.TooSlow] = "too-slow",
            [SitemapProblem.TooMany] = "too-many",
            [SitemapProblem.AddressesWithQueries] = "addresses-with-queries",
            [SitemapProblem.RobotsDisallowed] = "robots-disallowed",
            [SitemapProblem.RobotsUnreadable] = "robots-unreadable",
        }.ToFrozenDictionary();

    /// <summary>Wire name for each advertising network.</summary>
    public static FrozenDictionary<AdNetwork, string> AdNetworks { get; } =
        new Dictionary<AdNetwork, string>
        {
            [AdNetwork.Google] = "google",
            [AdNetwork.Microsoft] = "microsoft",
        }.ToFrozenDictionary();

    /// <summary>
    /// Reads a table backwards, so what a caller may name is exactly what may be reported.
    /// </summary>
    /// <typeparam name="TValue">The set being named.</typeparam>
    /// <param name="names">The wire name for each member.</param>
    /// <returns>The member for each wire name.</returns>
    private static FrozenDictionary<string, TValue> Invert<TValue>(FrozenDictionary<TValue, string> names)
        where TValue : notnull =>
        names.ToFrozenDictionary(entry => entry.Value, entry => entry.Key, StringComparer.Ordinal);
}
