using System.Collections.Immutable;
using Dewiride.Analytics.Application.Ingest;
using Dewiride.Analytics.Application.Sites;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Domain.Telemetry;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Dewiride.Analytics.Application.Tests.Ingest;

/// <summary>
/// Assembles an <see cref="EventIngestor"/> over controllable collaborators.
/// </summary>
/// <remarks>
/// The clock is frozen rather than read, because every timestamp and every derived value on a
/// stored event depends on it and an assertion against a moving clock is an assertion against
/// nothing. The sink records instead of verifying, so a test can state what was stored rather
/// than restate the call that stored it.
/// </remarks>
internal sealed class IngestHarness
{
    /// <summary>The instant every ingest in these tests is stamped with.</summary>
    public static readonly DateTimeOffset Now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Identifier of the site the harness resolves.</summary>
    public static readonly Guid SiteId = new("0197c0de-0000-7000-8000-000000000001");

    /// <summary>The organisation the harness's site belongs to.</summary>
    public static readonly Guid OrganizationId = new("0197c0de-0000-7000-8000-0000000000ff");

    /// <summary>What the network lookup resolves the harness's address to.</summary>
    public static readonly NetworkAttributes Somewhere =
        new("IN", "MH", "Pune", 24560, "Bharti Airtel");

    private readonly ISiteCatalog _catalog = Substitute.For<ISiteCatalog>();
    private readonly IVisitorKeyFactory _visitorKeys = Substitute.For<IVisitorKeyFactory>();
    private readonly INetworkLookup _network = Substitute.For<INetworkLookup>();
    private readonly ICrawlerAddressDirectory _crawlers = Substitute.For<ICrawlerAddressDirectory>();
    private readonly RememberedVisitors _visitors = new();
    private readonly CampaignReader _campaigns = new();
    private readonly RecordingSink _sink = new();
    private readonly FakeLogger<EventIngestor> _logger = new();

    private IngestHarness(
        SiteSnapshot? site,
        string? visitorKey,
        NetworkAttributes network,
        bool measuring,
        IReadOnlyList<string> ignoredSenders)
    {
        _catalog.FindAsync(SiteId, Arg.Any<CancellationToken>()).Returns(site);
        _visitorKeys
            .Derive(
                Arg.Any<Guid>(),
                Arg.Do<string?>(value => Connection = value),
                Arg.Any<string?>(),
                Arg.Any<DateTimeOffset>())
            .Returns(visitorKey);
        _network.Resolve(Arg.Any<string?>()).Returns(network);

        // Nobody, unless a test says otherwise. Stated rather than left to the substitute default,
        // because the difference between no company and an empty name is the difference between
        // a visit nothing was established about and one attributed to a company with no name.
        _crawlers.OperatorOf(Arg.Any<string?>()).Returns((string?)null);

        Ingestor = new EventIngestor(
            _catalog,
            new FixedAllowance(measuring),
            _visitorKeys,
            _network,
            _crawlers,
            new IgnoredSenders(ignoredSenders, _visitors),
            _campaigns,
            _sink,
            new FakeTimeProvider(Now),
            _logger);
    }

    /// <summary>
    /// The visitors whose visit is being turned away, as the ingestor asked for them to be held.
    /// </summary>
    /// <remarks>
    /// Held for ever here. How long a visitor is held is the memory's own business, and is pinned
    /// against the memory itself.
    /// </remarks>
    public IReadOnlyCollection<(Guid Site, string Visitor)> Remembered => _visitors.Held;

    /// <summary>
    /// Makes every address this harness ingests one the named company publishes for its crawlers.
    /// </summary>
    /// <param name="operatorName">The company.</param>
    /// <returns>The harness, for chaining.</returns>
    public IngestHarness Confirming(string operatorName)
    {
        _crawlers.OperatorOf(Arg.Any<string?>()).Returns(operatorName);
        return this;
    }

    /// <summary>
    /// Makes every address this harness is asked to read a campaign from name the one given.
    /// </summary>
    /// <remarks>
    /// Every address names none unless a test says otherwise, which is what the open-source edition
    /// reads from every address. What an address's query says is the reader's own business and is
    /// pinned against each reader; what the ingestor decides is which reports are read at all, and
    /// what becomes of the answer.
    /// </remarks>
    /// <param name="campaign">The campaign every address names.</param>
    /// <returns>The harness, for chaining.</returns>
    public IngestHarness Naming(Campaign campaign)
    {
        _campaigns.Answer = campaign;
        return this;
    }

    /// <summary>The addresses the ingestor asked to have a campaign read from, in the order it asked.</summary>
    public IReadOnlyList<Uri> CampaignsReadFrom => _campaigns.Asked;

    /// <summary>The subject under test.</summary>
    public EventIngestor Ingestor { get; }

    /// <summary>
    /// What the ingestor last asked for a visitor key to be derived from.
    /// </summary>
    /// <remarks>
    /// The key itself is a hash and says nothing about what went into it, so what a test can hold
    /// the ingestor to is what it handed over — which is the whole of the decision it makes about
    /// who a report was about.
    /// </remarks>
    public string? Connection { get; private set; }

    /// <summary>
    /// What the ingestor wrote to the log while it worked.
    /// </summary>
    /// <remarks>
    /// Nothing in the collector's answer says why a report was refused, so the log is the only
    /// place a refusal's reason exists and the only thing a test can hold it to.
    /// </remarks>
    public IReadOnlyList<FakeLogRecord> Logged => _logger.Collector.GetSnapshot();

    /// <summary>Events the ingestor stored, in the order it stored them.</summary>
    public IReadOnlyList<RawEvent> Stored => _sink.Written;

    /// <summary>The single event the ingestor stored.</summary>
    public RawEvent Single => _sink.Written.Should().ContainSingle().Subject;

    /// <summary>Builds a harness whose site catalog resolves one site.</summary>
    /// <param name="domain">The site's primary hostname.</param>
    /// <param name="retainQueryStrings">Whether the site keeps query strings.</param>
    /// <param name="captureClicks">Whether the site records the controls its visitors operate.</param>
    /// <param name="allowedOrigins">Origins the site permits, or empty for its own domain only.</param>
    /// <param name="visitorKey">The key the visitor-key factory returns.</param>
    /// <param name="network">What the address resolves to, or nothing when it resolves to nothing.</param>
    /// <param name="measuring">Whether the installation is still measuring this site's account.</param>
    /// <returns>The harness.</returns>
    public static IngestHarness ForSite(
        string domain = "example.com",
        bool retainQueryStrings = false,
        bool captureClicks = true,
        IEnumerable<string>? allowedOrigins = null,
        string? visitorKey = "9f2a1c4e8b6d0a3f",
        NetworkAttributes? network = null,
        bool measuring = true) =>
        new(
            Site(domain, retainQueryStrings, captureClicks, allowedOrigins),
            visitorKey,
            network ?? Somewhere,
            measuring,
            ignoredSenders: []);

    /// <summary>
    /// Builds a harness for an installation that does not keep visits from some websites.
    /// </summary>
    /// <param name="senders">The websites, as the installation was configured with them.</param>
    /// <param name="allowedOrigins">Origins the site permits, or empty for its own domain only.</param>
    /// <param name="visitorKey">The key the visitor-key factory returns.</param>
    /// <returns>The harness.</returns>
    public static IngestHarness Ignoring(
        IReadOnlyList<string> senders,
        IEnumerable<string>? allowedOrigins = null,
        string? visitorKey = "9f2a1c4e8b6d0a3f") =>
        new(
            Site("example.com", retainQueryStrings: false, captureClicks: true, allowedOrigins),
            visitorKey,
            Somewhere,
            measuring: true,
            senders);

    /// <summary>Builds a harness whose site catalog resolves nothing.</summary>
    /// <returns>The harness.</returns>
    public static IngestHarness WithNoSuchSite() =>
        new(site: null, visitorKey: null, network: NetworkAttributes.Unresolved, measuring: true, ignoredSenders: []);

    /// <summary>Runs one ingest.</summary>
    /// <param name="command">The report.</param>
    /// <param name="context">What the server observed, or a browser report from the site itself.</param>
    /// <returns>The outcome.</returns>
    public Task<IngestOutcome> IngestAsync(IngestCommand command, IngestContext? context = null) =>
        Ingestor.IngestAsync(command, context ?? BrowserRequest(), CancellationToken.None);

    /// <summary>Runs one ingest and reads back everything it says.</summary>
    /// <param name="command">The report.</param>
    /// <param name="context">What the server observed, or a browser report from the site itself.</param>
    /// <returns>What became of the report, and whether its website records presses.</returns>
    public Task<IngestReceipt> ReceiptOfAsync(IngestCommand command, IngestContext? context = null) =>
        Ingestor.IngestWithReceiptAsync(command, context ?? BrowserRequest(), CancellationToken.None);

    /// <summary>Builds a report of the shape the browser tracker sends.</summary>
    /// <param name="url">Absolute URL of the page.</param>
    /// <param name="kind">What is being reported.</param>
    /// <returns>The report.</returns>
    public static IngestCommand PageView(string url = "https://example.com/posts/hello", EventKind kind = EventKind.PageView) =>
        new()
        {
            SiteId = SiteId,
            Kind = kind,
            Url = url,
        };

    /// <summary>Builds the server-side half of a browser request.</summary>
    /// <param name="origin">Value of the Origin header, or null when the browser sent none.</param>
    /// <param name="address">The address the request arrived from.</param>
    /// <returns>What the server observed.</returns>
    public static IngestContext BrowserRequest(
        string? origin = "https://example.com",
        string address = "203.0.113.7") =>
        new()
        {
            Surface = IngestSurface.BrowserTracker,
            // A whole one rather than an abbreviation. Its later half is where a browser names
            // itself, so a shortened string would make every test about what a visit was made on
            // agree with the wrong answer.
            UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                + "(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            IpAddress = address,
            RequestOrigin = origin,
        };

    /// <summary>
    /// An allowance with one settled answer, written out rather than substituted.
    /// </summary>
    /// <remarks>
    /// A substitute set up to return a <see cref="ValueTask{TResult}"/> hands back the same
    /// instance on every call, and a value task may only be consumed once.
    /// </remarks>
    /// <param name="measuring">The answer this allowance gives.</param>
    private sealed class FixedAllowance(bool measuring) : IMeasurementAllowance
    {
        public ValueTask<bool> AllowsAsync(SiteSnapshot site, CancellationToken cancellationToken) =>
            ValueTask.FromResult(measuring);
    }

    private static SiteSnapshot Site(
        string domain,
        bool retainQueryStrings,
        bool captureClicks,
        IEnumerable<string>? allowedOrigins) =>
        new()
        {
            Id = SiteId,
            OrganizationId = OrganizationId,
            Domain = domain,
            RetainQueryStrings = retainQueryStrings,
            CaptureClicks = captureClicks,
            AllowedOrigins = allowedOrigins?.ToImmutableArray() ?? [],
        };

    /// <summary>A memory of turned-away visitors that never forgets one.</summary>
    private sealed class RememberedVisitors : IIgnoredVisitors
    {
        private readonly HashSet<(Guid Site, string Visitor)> _held = [];

        public IReadOnlyCollection<(Guid Site, string Visitor)> Held => _held;

        public void Remember(Guid siteId, string visitorKey) => _held.Add((siteId, visitorKey));

        public bool Recalls(Guid siteId, string visitorKey) => _held.Contains((siteId, visitorKey));
    }

    /// <summary>A campaign reader with one settled answer, which remembers what it was asked about.</summary>
    private sealed class CampaignReader : ICampaignTags
    {
        private readonly List<Uri> _asked = [];

        public Campaign? Answer { get; set; }

        public IReadOnlyList<Uri> Asked => _asked;

        public Campaign? NamedBy(Uri page)
        {
            _asked.Add(page);
            return Answer;
        }
    }

    private sealed class RecordingSink : IEventSink
    {
        public List<RawEvent> Written { get; } = [];

        public Task WriteAsync(RawEvent rawEvent, CancellationToken cancellationToken)
        {
            Written.Add(rawEvent);
            return Task.CompletedTask;
        }

        public Task WriteBatchAsync(IReadOnlyCollection<RawEvent> rawEvents, CancellationToken cancellationToken)
        {
            Written.AddRange(rawEvents);
            return Task.CompletedTask;
        }
    }
}
