using Dewiride.Analytics.Application.Sites;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Domain.Telemetry;
using Microsoft.Extensions.Logging;

namespace Dewiride.Analytics.Application.Ingest;

/// <summary>
/// Turns an untrusted report from a capture surface into a stored event.
/// </summary>
/// <remarks>
/// The collector is a public endpoint with no authentication, so this is where the trust
/// boundary is drawn. Three things happen in order and none of them may be skipped: the site is
/// resolved, the request's origin is checked against what that site permits, and the payload is
/// parsed into a shape the rest of the system can rely on.
/// </remarks>
/// <param name="siteCatalog">Resolves the site a report claims to belong to.</param>
/// <param name="allowance">Decides whether this installation is still measuring the site.</param>
/// <param name="visitorKeyFactory">Derives the daily-rotated visitor key.</param>
/// <param name="networkLookup">Resolves where the visitor's address is and whose network it is on.</param>
/// <param name="crawlerAddresses">Recognises an address a company vouches for as its own crawlers'.</param>
/// <param name="ignoredSenders">The websites whose visitors this installation does not keep.</param>
/// <param name="campaignTags">Reads which advert or tagged link a page view was opened from.</param>
/// <param name="eventSink">Durable storage for accepted events.</param>
/// <param name="timeProvider">Source of the authoritative server timestamp.</param>
/// <param name="logger">Records why a report was turned away, for the operator alone.</param>
public sealed partial class EventIngestor(
    ISiteCatalog siteCatalog,
    IMeasurementAllowance allowance,
    IVisitorKeyFactory visitorKeyFactory,
    INetworkLookup networkLookup,
    ICrawlerAddressDirectory crawlerAddresses,
    IgnoredSenders ignoredSenders,
    ICampaignTags campaignTags,
    IEventSink eventSink,
    TimeProvider timeProvider,
    ILogger<EventIngestor> logger)
{
    /// <summary>Longest URL accepted. Anything beyond this is a payload to be rejected, not a page.</summary>
    private const int MaxUrlLength = 2048;

    /// <summary>Longest referrer accepted.</summary>
    private const int MaxReferrerLength = 2048;

    /// <summary>
    /// Longest declared language accepted. A language tag is a handful of characters; this is
    /// generous enough for the longest well-formed one and short enough that the field cannot be
    /// used to carry a payload.
    /// </summary>
    private const int MaxLanguageLength = 35;

    /// <summary>
    /// Longest control name stored. A control is named in a few words; the tracker cuts it to
    /// this and the cut is applied again here, because the tracker runs on somebody else's page
    /// and nothing it sends is a promise.
    /// </summary>
    private const int MaxActionLabelLength = 64;

    /// <summary>
    /// Longest control destination stored. Generous for a path on the site and far past the
    /// longest possible hostname.
    /// </summary>
    private const int MaxActionTargetLength = 512;

    /// <summary>Longest correlation identifier accepted.</summary>
    private const int MaxCorrelationIdLength = 64;

    /// <summary>
    /// Longest user agent stored. Real ones run to a couple of hundred characters; the header can
    /// carry tens of kilobytes, and every one of those bytes would be stored on every event.
    /// </summary>
    private const int MaxUserAgentLength = 1024;

    /// <summary>
    /// Longest content type stored. The column is held as a small set of repeated values, and one
    /// arbitrarily long entry would spoil that for the whole site.
    /// </summary>
    private const int MaxContentTypeLength = 128;

    /// <summary>Largest meaningful scroll depth.</summary>
    private const byte MaxScrollDepthPercent = 100;

    /// <summary>
    /// The earliest time of day a client may claim, in Unix milliseconds: the start of 1900.
    /// </summary>
    /// <remarks>
    /// With <see cref="LatestClientTimestampMs"/>, the range the store keeps a time to the
    /// millisecond in. Nothing that keeps time reads a year outside it, so a claim beyond either end
    /// is no clock at all — and one beyond what a date can hold would otherwise fail while the
    /// report is being built.
    /// </remarks>
    private const long EarliestClientTimestampMs = -2_208_988_800_000;

    /// <summary>
    /// The latest time of day a client may claim, in Unix milliseconds: the last moment of 2299.
    /// </summary>
    private const long LatestClientTimestampMs = 10_413_791_999_999;

    /// <summary>
    /// Longest host written to the log. Past this the value is not a hostname somebody has
    /// misconfigured, and there is nothing to be learnt from the rest of it.
    /// </summary>
    private const int MaxLoggedHostLength = 128;

    /// <summary>
    /// Longest town name stored. Generous enough for the longest real one and short enough that
    /// nothing arriving from the reference data can become a payload.
    /// </summary>
    private const int MaxPlaceNameLength = 96;

    /// <summary>Longest network owner stored. The column holds a small set of repeated values.</summary>
    private const int MaxNetworkOwnerLength = 96;

    /// <summary>
    /// Validates a report and, if it is acceptable, writes it.
    /// </summary>
    /// <param name="command">The untrusted payload.</param>
    /// <param name="context">What the server observed about the request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What became of the report.</returns>
    public async Task<IngestOutcome> IngestAsync(
        IngestCommand command,
        IngestContext context,
        CancellationToken cancellationToken) =>
        (await IngestWithReceiptAsync(command, context, cancellationToken).ConfigureAwait(false)).Outcome;

    /// <summary>
    /// Validates a report, writes it if it is acceptable, and says whether its website records
    /// what visitors press.
    /// </summary>
    /// <remarks>
    /// The browser's collector passes the answer on, so that the tracker listens for presses only
    /// on a website that keeps them. It is yes only for a report that was written: a website that
    /// does not exist, one no longer measured, an origin it does not accept and a website that
    /// records no presses all answer alike, so no refusal says why it was refused.
    /// </remarks>
    /// <param name="command">The untrusted payload.</param>
    /// <param name="context">What the server observed about the request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What became of the report, and whether its website records presses.</returns>
    public async Task<IngestReceipt> IngestWithReceiptAsync(
        IngestCommand command,
        IngestContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        if (!TryParseUrl(command.Url, out var url) || !HasPlausibleMeasurements(command))
        {
            return Refused(IngestOutcome.Invalid);
        }

        var site = await siteCatalog.FindAsync(command.SiteId, cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            Log.UnknownSite(logger, command.SiteId);
            return Refused(IngestOutcome.Rejected);
        }

        // Asked before anything is parsed out of the payload, because it is a question about the
        // account rather than about the report: where the answer is no, none of the work below it
        // is work worth doing. A report turned away here is answered as one for a website that
        // does not exist, and nothing in the answer says why: whoever runs the measured website
        // learns that from their own dashboard.
        if (!await allowance.AllowsAsync(site, cancellationToken).ConfigureAwait(false))
        {
            return Refused(IngestOutcome.Rejected);
        }

        if (!IsOriginPermitted(site, context.RequestOrigin, url.Host, out var candidateHost))
        {
            // Asked before the host is rendered rather than after. This address is public and
            // takes no credential, so on a refusal that nobody has turned the log on for, the
            // work of making an attacker's value safe to write is work an attacker chose.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                var refusedHost = Loggable(candidateHost);
                Log.OriginRefused(logger, refusedHost, site.Domain, site.Id);
            }

            return Refused(IngestOutcome.Rejected);
        }

        // Turned off, so the report is dropped where it arrives rather than stored and filtered
        // out of every later question. A setting that governs what is kept has to govern what is
        // written, or turning it off leaves everything already collected in place and collects
        // more.
        if (command.Kind == EventKind.Action && !site.CaptureClicks)
        {
            return Refused(IngestOutcome.Rejected);
        }

        var receivedAt = timeProvider.GetUtcNow();
        var referrer = Truncate(PathOnly(command.Referrer), MaxReferrerLength);

        // Resolved here rather than by a later job, because the address it is resolved from is
        // erased 72 hours after this row is written. An attribute missed on the way in cannot be
        // recovered afterwards: there would be nothing left to recover it from. It also has to be
        // known before the visitor key below, which on a rented network is derived from the
        // network rather than from the address.
        var network = networkLookup.Resolve(context.IpAddress);
        var visitorKey = visitorKeyFactory.Derive(
            site.Id,
            VisitorConnection.Identifying(context.IpAddress, network.AutonomousSystem),
            context.UserAgent,
            receivedAt);

        // Dropped where it arrives, and so is everything its visitor sends until the visit is over.
        // Stored and left for the engine to judge, a visit would already be on the screen that shows
        // who is here now — and the screen's first line says where somebody came from, which is
        // exactly what a program naming one website in every visit it makes is there to put in
        // front of whoever reads it.
        if (ignoredSenders.TurnsAway(site.Id, SenderOf(referrer, site), visitorKey))
        {
            Log.SenderIgnored(logger, site.Id);
            return Refused(IngestOutcome.Rejected);
        }

        var derived = new Derived(receivedAt, referrer, network, visitorKey);
        var rawEvent = BuildEvent(command, context, site, url, derived);

        await eventSink.WriteAsync(rawEvent, cancellationToken).ConfigureAwait(false);
        return new IngestReceipt(IngestOutcome.Accepted, site.CaptureClicks);
    }

    /// <summary>A report that was not written, which says nothing about its website.</summary>
    private static IngestReceipt Refused(IngestOutcome outcome) => new(outcome, RecordsPresses: false);

    /// <summary>
    /// The website a report says its page was reached from, or nothing where it names none or the
    /// page was reached from the website itself.
    /// </summary>
    /// <remarks>
    /// A page view is what names one; the rest of what a page sends names none and belongs to the
    /// visit its page view began. A page reached from the website's own pages is never a sender's,
    /// whatever a list says, because a website listing its own address would otherwise turn away
    /// every visitor who went on to a second page.
    /// </remarks>
    /// <param name="referrer">Where the report says the page was reached from, as it is stored.</param>
    /// <param name="site">The website the report is for.</param>
    /// <returns>The sender's host, in the ASCII form a browser sends it, or nothing.</returns>
    private static string? SenderOf(string? referrer, SiteSnapshot site)
    {
        if (!Uri.TryCreate(referrer, UriKind.Absolute, out var parsed))
        {
            return null;
        }

        var host = parsed.IdnHost.ToLowerInvariant();

        return IsPublishedAt(site, host.TrimEnd('.')) ? null : host;
    }

    private RawEvent BuildEvent(
        IngestCommand command,
        IngestContext context,
        SiteSnapshot site,
        Uri url,
        Derived derived)
    {
        var (receivedAt, referrer, network, visitorKey) = derived;
        var clientTimestamp = ToTimestamp(command.ClientTimestampUnixMs);

        // Only a report about an operated control may describe one. Anything else claiming to is
        // a caller filling in fields that do not belong to what it says it is reporting, and the
        // claim is dropped rather than stored beside a page view nobody would expect to carry it.
        var operated = command.Kind == EventKind.Action;

        var client = ClientProfiler.Profile(context.UserAgent, context.Hints);

        // The only thing recorded here that the sender could not have written for itself, and the
        // only route this product has to saying whose crawler a visit was rather than whose it said
        // it was. Almost every request resolves to nothing, which is the ordinary answer and not a
        // failure to establish anything.
        var confirmed = NullIfEmpty(crawlerAddresses.OperatorOf(context.IpAddress));

        // Only an arrival names how somebody got here. A report about a page already open carries
        // the same address, and reading a campaign out of it again would say nothing new.
        var campaign = command.Kind == EventKind.PageView ? campaignTags.NamedBy(url) : null;

        return new RawEvent
        {
            EventId = Guid.CreateVersion7(receivedAt),
            SiteId = site.Id,
            Kind = command.Kind,
            Surface = context.Surface,
            ServerTimestamp = receivedAt,
            ClientTimestamp = clientTimestamp,
            ClockSkewMs = CalculateClockSkewMs(clientTimestamp, receivedAt),
            VisitorKey = visitorKey,
            Host = url.Host,
            Path = PagePath.Of(url),
            QueryString = site.RetainQueryStrings ? NullIfEmpty(url.Query) : null,
            Referrer = referrer,
            ReferrerDomain = ExtractHost(referrer),
            Campaign = campaign,
            UserAgent = Truncate(context.UserAgent, MaxUserAgentLength),
            StatusCode = context.StatusCode,
            ContentType = Truncate(context.ContentType, MaxContentTypeLength),
            ResponseBytes = context.ResponseBytes,
            IpAddress = context.IpAddress,
            CountryCode = NullIfEmpty(network.CountryCode),
            Subdivision = Truncate(network.Subdivision, MaxPlaceNameLength),
            City = Truncate(network.City, MaxPlaceNameLength),
            AutonomousSystem = network.AutonomousSystem,
            NetworkOwner = Truncate(network.NetworkOwner, MaxNetworkOwnerLength),
            ConfirmedOperator = confirmed,
            ViewportWidth = command.ViewportWidth,
            ViewportHeight = command.ViewportHeight,
            Language = Truncate(command.Language, MaxLanguageLength),
            TimezoneOffsetMinutes = command.TimezoneOffsetMinutes,
            DeviceClass = client.Device,
            BrowserFamily = NullIfEmpty(client.BrowserFamily),
            OperatingSystem = NullIfEmpty(client.OperatingSystem),
            DeclaredMobile = context.Hints.Mobile,
            EngagedMs = command.EngagedMs,
            ScrollDepthPercent = command.ScrollDepthPercent,
            HadPointerInteraction = command.HadPointerInteraction,
            HadKeyboardInteraction = command.HadKeyboardInteraction,
            DeclaredWebDriver = command.DeclaredWebDriver,
            ActionControl = operated ? command.ActionControl : ControlKind.Unknown,
            ActionLabel = operated ? Truncate(command.ActionLabel, MaxActionLabelLength) : null,
            ActionTarget = operated ? Truncate(command.ActionTarget, MaxActionTargetLength) : null,
            ActionTargetKind = operated ? command.ActionTargetKind : TargetKind.None,
            CorrelationId = Truncate(command.CorrelationId, MaxCorrelationIdLength),
        };
    }

    /// <summary>
    /// Rejects measurements that cannot describe anything that happened.
    /// </summary>
    /// <remarks>
    /// Only impossibilities. Merely surprising values — an implausibly large viewport, a page held
    /// open for a week — are kept, because a report that does not add up is evidence about what
    /// produced it, and discarding it here would hide the very thing this product exists to find.
    /// </remarks>
    private static bool HasPlausibleMeasurements(IngestCommand command) =>
        IsNonNegative(command.ViewportWidth)
        && IsNonNegative(command.ViewportHeight)
        && IsNonNegative(command.EngagedMs)
        && command.ScrollDepthPercent is null or <= MaxScrollDepthPercent
        && command.ClientTimestampUnixMs is null or (>= EarliestClientTimestampMs and <= LatestClientTimestampMs);

    private static bool IsNonNegative(int? value) => value is null or >= 0;

    /// <summary>
    /// Decides whether a request may report for a site.
    /// </summary>
    /// <remarks>
    /// With no explicit allow-list a site accepts its own hostname and any subdomain of it, which
    /// is what a normal installation needs. The check falls back to the reported page's own host
    /// when no Origin header is present, because several capture surfaces are server-side and
    /// legitimately have no browser origin.
    /// </remarks>
    /// <param name="site">The site the report claims to belong to.</param>
    /// <param name="requestOrigin">The origin the request arrived with, if any.</param>
    /// <param name="urlHost">The host of the page the report describes.</param>
    /// <param name="candidate">The host that was judged, so a refusal can say what it saw.</param>
    /// <returns>Whether the report may be stored against this site.</returns>
    private static bool IsOriginPermitted(
        SiteSnapshot site,
        string? requestOrigin,
        string urlHost,
        out string? candidate)
    {
        var judged = NormalizeHost(requestOrigin) ?? NormalizeHost(urlHost);
        candidate = judged;

        return judged is not null && IsPublishedAt(site, judged);
    }

    /// <summary>
    /// Whether a host is one of the addresses a site is published at.
    /// </summary>
    /// <param name="site">The site.</param>
    /// <param name="host">The host, in lower case.</param>
    /// <returns>Whether the site is published at it.</returns>
    private static bool IsPublishedAt(SiteSnapshot site, string host) =>
        PublishedHosts.Covers(site.Domain, site.AllowedOrigins.AsSpan(), host);

    /// <summary>
    /// Renders a host safe to write to a log.
    /// </summary>
    /// <remarks>
    /// The value comes from an Origin header or from the address a report gave for itself, so it
    /// is written by whoever sent the request and not by a browser this product trusts. A log is
    /// a line-oriented file that people and collectors both read as one record per line, so a
    /// newline in it forges records; anything outside what a hostname is made of is replaced
    /// rather than escaped, because none of it can be a real answer to this question anyway.
    /// </remarks>
    /// <param name="host">The host that was judged.</param>
    /// <returns>A bounded string containing only characters a hostname may hold.</returns>
    private static string Loggable(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return "(none)";
        }

        var length = Math.Min(host.Length, MaxLoggedHostLength);
        return string.Create(length, host, static (span, source) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                var character = source[index];
                span[index] = IsHostCharacter(character) ? character : '?';
            }
        });
    }

    private static bool IsHostCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character)
        || character is '.' or '-' or ':' or '[' or ']' or '_';

    private static string? NormalizeHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absolute))
        {
            return absolute.Host.ToLowerInvariant();
        }

        return trimmed.TrimEnd('.').ToLowerInvariant();
    }

    private static bool TryParseUrl(string value, out Uri url)
    {
        url = null!;

        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxUrlLength)
        {
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        url = parsed;
        return true;
    }

    private static string? ExtractHost(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var parsed) ? parsed.Host.ToLowerInvariant() : null;

    /// <summary>
    /// The address somebody came from, without whatever followed its path.
    /// </summary>
    /// <remarks>
    /// Everything this product asks of a referrer is answered by the site it names and the page on
    /// it. What follows the path is where a search box puts what somebody searched for — on another
    /// site, or on this one, where going from the results to a page would otherwise carry the search
    /// onto that page's reading. It is cut here, for every way a visit can be reported, so that no
    /// reporter has to be trusted to have cut it first.
    /// </remarks>
    /// <param name="value">The referrer as reported.</param>
    /// <returns>The referrer up to its first question mark or hash, or the value unchanged.</returns>
    private static string? PathOnly(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var end = value.AsSpan().IndexOfAny('?', '#');

        return end < 0 ? value : value[..end];
    }

    private static DateTimeOffset? ToTimestamp(long? unixMilliseconds) =>
        unixMilliseconds is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds.Value);

    /// <summary>
    /// Difference between the client's claimed time and the server's, clamped to what fits a
    /// day either way. A client claiming a time years adrift is itself the signal; the exact
    /// magnitude beyond a day carries no additional meaning.
    /// </summary>
    private static int CalculateClockSkewMs(DateTimeOffset? clientTimestamp, DateTimeOffset receivedAt)
    {
        if (clientTimestamp is null)
        {
            return 0;
        }

        var skew = (clientTimestamp.Value - receivedAt).TotalMilliseconds;
        const double limit = 24 * 60 * 60 * 1000d;

        return (int)Math.Clamp(skew, -limit, limit);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>
    /// What the collector works out about a report before deciding whether to keep it.
    /// </summary>
    /// <param name="ReceivedAt">The instant the report arrived, by the server's clock.</param>
    /// <param name="Referrer">Where the report says its page was reached from, as it is stored.</param>
    /// <param name="Network">Where the address is and whose network it is on.</param>
    /// <param name="VisitorKey">The visitor, or nothing where no key could be derived.</param>
    private readonly record struct Derived(
        DateTimeOffset ReceivedAt,
        string? Referrer,
        NetworkAttributes Network,
        string? VisitorKey);

    /// <summary>
    /// Why a report was turned away, written for whoever runs the installation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only here. The collector answers every refusal alike, as it answers a report for a website
    /// that does not exist, because telling a caller why it was turned away would tell it which
    /// site identifiers are real and which hosts a website accepts — so the reason is put where the
    /// machine's owner can read it and the sender cannot.
    /// </para>
    /// <para>
    /// All are written at debug level, and that is a decision rather than an oversight: the
    /// address is public and unauthenticated, so anything logged for every refused request is a
    /// log file whose size is chosen by whoever is scanning the internet that day. They are here
    /// to be turned on for the ten minutes it takes to find out why a freshly installed snippet
    /// is reporting nothing, or why a visit that was expected never arrived.
    /// </para>
    /// <para>
    /// None names the website a turned-away visit said it came from. It is written by whoever sent
    /// the report, and the operator who listed it already knows which websites are listed.
    /// </para>
    /// </remarks>
    private static partial class Log
    {
        [LoggerMessage(
            EventId = 4101,
            Level = LogLevel.Debug,
            Message = "Report refused: no site {SiteId} on this installation.")]
        public static partial void UnknownSite(ILogger logger, Guid siteId);

        [LoggerMessage(
            EventId = 4102,
            Level = LogLevel.Debug,
            Message = "Report refused: site {SiteId} is registered as {Domain} and accepts only "
                + "that address and addresses below it, so a report from {Candidate} is not stored.")]
        public static partial void OriginRefused(
            ILogger logger,
            string candidate,
            string domain,
            Guid siteId);

        [LoggerMessage(
            EventId = 4103,
            Level = LogLevel.Debug,
            Message = "Report refused: it belongs to a visit to site {SiteId} from a website this "
                + "installation does not keep visits from.")]
        public static partial void SenderIgnored(ILogger logger, Guid siteId);
    }
}
