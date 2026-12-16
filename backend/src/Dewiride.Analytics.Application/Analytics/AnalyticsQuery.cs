using System.Collections.Immutable;
using Dewiride.Analytics.Application.Telemetry;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Application.Analytics;

/// <summary>
/// The complete vocabulary of questions that may be asked of the telemetry store.
/// </summary>
/// <remarks>
/// <para>
/// The constructor is <c>private protected</c>, so the cases live here and are added here. The
/// SQL compiler in the ClickHouse infrastructure project pattern-matches over them and builds
/// statements from a static identifier allow-list with every value bound as a parameter, which
/// means there is no code path anywhere that turns caller-supplied text into SQL. A question the
/// compiler has not been taught produces no statement at all: it throws.
/// </para>
/// <para>
/// That property carries more weight here than in an ordinary application, because this
/// product's own dataset is attacker-controlled text — user agents, referrers, and the URL
/// paths crawlers ask for. It is also what makes the natural-language layer safe to build
/// later: the model chooses <em>which</em> of these questions to ask and never how to
/// execute one.
/// </para>
/// </remarks>
public abstract record AnalyticsQuery
{
    private protected AnalyticsQuery(TimeRange range)
    {
        Range = range;
    }

    /// <summary>The window the question is asked over.</summary>
    public TimeRange Range { get; }
}

/// <summary>
/// Headline totals for a site over a window.
/// </summary>
/// <remarks>
/// Asked of everybody the window holds or of the people alone, by the same arithmetic over
/// fewer reports — so a total about people is a share of the total about everybody rather than a
/// second, differently-derived number.
/// </remarks>
/// <param name="Range">The window to summarise.</param>
public sealed record OverviewQuery(TimeRange Range) : AnalyticsQuery(Range)
{
    /// <summary>Who the totals are about.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// A single metric bucketed over time.
/// </summary>
/// <remarks>
/// Asked of people alone it is the same buckets over fewer reports, so the buckets add up to the
/// headline asked of the same people. The last stretch of a running period holds visits nothing
/// has judged yet, which the caller says beside the answer rather than in it.
/// </remarks>
/// <param name="Range">The window to cover.</param>
/// <param name="Granularity">Bucket size.</param>
/// <param name="Metric">Which metric to bucket.</param>
public sealed record TimeSeriesQuery(TimeRange Range, TimeGranularity Granularity, TimeSeriesMetric Metric)
    : AnalyticsQuery(Range)
{
    /// <summary>Who the series counts.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>Bucket size for a time series.</summary>
/// <remarks>
/// <para>
/// Every bucket is cut on the calendar the website keeps, in its configured time zone, and named
/// by the instant it begins: the top of an hour, or the start of a day, of a Monday or of the first
/// of a month — its midnight, or the first instant the clocks show that day where they skip
/// midnight. A bucket keeps its calendar length wherever the clocks change inside it, so a day can
/// be twenty-three or twenty-five hours long and is still one day, and a week or a month across a
/// change is still one bucket. A window holds one bucket for each day, week or month of the
/// website's calendar it reaches into, whether or not anything happened in it.
/// </para>
/// <para>
/// The first and last buckets of a window need not lie inside it. A window opening on a Wednesday
/// has a first week named after the Monday before, and a window closing mid-month a last month
/// named after its first; each counts only what the window holds, never the part of the bucket
/// outside it.
/// </para>
/// <para>
/// A bucket counts each visitor key once, however long the bucket is. A key covers one UTC day, so
/// a bucket longer than a day counts somebody once for every day their key was rebuilt on — and
/// because the key's day is UTC's rather than the website's, somebody who reads on both sides of a
/// local midnight away from UTC under one key is one visitor in the week holding both readings and
/// one in each of the two days. A week or a month can therefore hold fewer visitors than its days
/// added up, and never more.
/// </para>
/// </remarks>
public enum TimeGranularity
{
    /// <summary>One bucket per hour.</summary>
    Hour = 1,

    /// <summary>One bucket per day, in the site's configured time zone.</summary>
    Day = 2,

    /// <summary>
    /// One bucket per week, Monday to Sunday as ISO 8601 has it, in the site's configured time
    /// zone.
    /// </summary>
    Week = 3,

    /// <summary>One bucket per calendar month, in the site's configured time zone.</summary>
    Month = 4,
}

/// <summary>Which metric a time series reports.</summary>
public enum TimeSeriesMetric
{
    /// <summary>Number of page views.</summary>
    PageViews = 1,

    /// <summary>Number of distinct visitor keys observed.</summary>
    Visitors = 2,
}

/// <summary>
/// Who a question about a window is asked about.
/// </summary>
/// <remarks>
/// <para>
/// A population narrows the reports a question counts and never the arithmetic: the same
/// statement is asked, over the reports of fewer visits. So every figure asked of people is a
/// share of the figure asked of everybody, and a screen kept to people adds up.
/// </para>
/// <para>
/// "People" is a verdict. It is the visits the engine concluded were people, under the newest
/// ruleset to judge each one, and nothing else: a visit nothing has judged yet is not among them,
/// however like a person it looks, and neither is one the engine could not tell.
/// </para>
/// <para>
/// Only the questions answered from activity carry one. The questions answered from verdicts
/// already say what each visit was; the account of one visit is about that visit whoever made it;
/// and what is happening now is counted rather than judged.
/// </para>
/// </remarks>
public enum Population
{
    /// <summary>Every visit the window holds, judged or not.</summary>
    Everybody = 1,

    /// <summary>The visits the engine concluded were people.</summary>
    People = 2,
}

/// <summary>
/// One slice of the pages a site's traffic went to, busiest first.
/// </summary>
/// <remarks>
/// <para>
/// Counted as pages delivered rather than as reports received, on the same terms as
/// <see cref="OverviewQuery"/>, so a share taken against the headline total is a share of the
/// same arithmetic rather than of a second, differently-derived number. Asked of people alone, it
/// is the same arithmetic over the reports the verdicts on people cover, so a share is still a
/// share of the headline it sits under.
/// </para>
/// <para>
/// Every address the window holds is reachable by asking for successive slices. The ordering is
/// total — busiest first, and the address itself breaks a tie — so a page of results does not
/// shuffle beneath somebody moving through them.
/// </para>
/// </remarks>
public sealed record SitePagesQuery : AnalyticsQuery
{
    /// <summary>
    /// Most pages any one question may ask for.
    /// </summary>
    /// <remarks>
    /// A documentation site has thousands of addresses and every one of them is a group in the
    /// store. This bounds one answer, not the work behind it, which is why the window is bounded
    /// separately and why the whole list is reached a slice at a time rather than at once.
    /// </remarks>
    public const int MostPages = 100;

    /// <summary>Asks for a slice of the pages in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="limit">How many pages to return, at most <see cref="MostPages"/>.</param>
    /// <param name="offset">How many of the busiest pages to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SitePagesQuery(TimeRange range, int limit, int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPages);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        Limit = limit;
        Offset = offset;
    }

    /// <summary>How many pages to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the busiest pages to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Who the pages were delivered to.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// One slice of what a site's visitors operated, most pressed first.
/// </summary>
/// <remarks>
/// <para>
/// Answered from presses alone, with none of the reconciliation the page counts need. A press can
/// only be seen by something running in the visitor's own browser, so there is no second sighting
/// of it to recognise and nothing to fold together.
/// </para>
/// <para>
/// The ordering is total — most pressed first, then the name, then the kind — so successive slices
/// neither repeat a row nor skip one.
/// </para>
/// </remarks>
public sealed record SiteActionsQuery : AnalyticsQuery
{
    /// <summary>Most controls any one question may ask for.</summary>
    public const int MostControls = 100;

    /// <summary>Asks for a slice of what was operated in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="grouping">What the presses are gathered by.</param>
    /// <param name="limit">How many rows to return, at most <see cref="MostControls"/>.</param>
    /// <param name="offset">How many of the most pressed to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The grouping is not one this product defines, the limit is outside its bounds, or the
    /// offset is negative.
    /// </exception>
    public SiteActionsQuery(TimeRange range, ActionGrouping grouping, int limit, int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostControls);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        if (!Enum.IsDefined(grouping))
        {
            throw new ArgumentOutOfRangeException(nameof(grouping));
        }

        Grouping = grouping;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>What the presses are gathered by.</summary>
    public ActionGrouping Grouping { get; }

    /// <summary>How many rows to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the most pressed to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Who the presses are counted for.</summary>
    /// <remarks>
    /// A press is reported by the visitor's own browser under the browser's own key, which is the
    /// key a verdict names — so presses are kept by the verdict on the visit they were made in
    /// without any of the reconciliation the page counts need.
    /// </remarks>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// What a window's presses are gathered by.
/// </summary>
public enum ActionGrouping
{
    /// <summary>By the control itself: what it said, and what sort of thing it was.</summary>
    Control = 1,

    /// <summary>
    /// By the host a press led to, counting only the presses that led off the site. Where a press
    /// led on the site is answered by the pages themselves.
    /// </summary>
    Destination = 2,
}

/// <summary>
/// One slice of the places a site's traffic came from, busiest first.
/// </summary>
/// <remarks>
/// <para>
/// Counted per visitor rather than per page, because a place is a fact about people rather than
/// about pages: one reader in Pune who works through forty pages is one reader in Pune, and
/// ranking places by pages read would put whoever browses most at the top of a list that claims
/// to be about where an audience is. Counted per visitor within whoever the question is asked
/// about: a person is settled on one place, one source and one device on the same terms as
/// everybody is.
/// </para>
/// <para>
/// Read a slice at a time on the same terms as <see cref="SitePagesQuery"/>, with the same total
/// ordering, so successive slices neither repeat a place nor skip one.
/// </para>
/// </remarks>
public sealed record SiteLocationsQuery : AnalyticsQuery
{
    /// <summary>Most places any one question may ask for.</summary>
    public const int MostPlaces = 100;

    /// <summary>Asks for a slice of the places in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="grouping">Whether to group by country or by town.</param>
    /// <param name="limit">How many places to return, at most <see cref="MostPlaces"/>.</param>
    /// <param name="offset">How many of the busiest places to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SiteLocationsQuery(TimeRange range, LocationGrouping grouping, int limit, int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPlaces);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        Grouping = grouping;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>What each row stands for.</summary>
    public LocationGrouping Grouping { get; }

    /// <summary>How many places to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the busiest places to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Whose places are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>What one row of a place list stands for.</summary>
public enum LocationGrouping
{
    /// <summary>One row per country.</summary>
    Country = 1,

    /// <summary>
    /// One row per town.
    /// </summary>
    /// <remarks>
    /// Towns are an estimate: address ranges are allocated to networks rather than to streets, so
    /// the answer is frequently the nearest sizeable town rather than where the visitor is.
    /// </remarks>
    Town = 2,

    /// <summary>
    /// One row per network the visitors came over.
    /// </summary>
    /// <remarks>
    /// The one grouping here that answers a question about authenticity rather than about an
    /// audience. A country tells a publisher who is reading them; a network tells them whether
    /// those readers are people at all, because a hundred readers arriving from one company's
    /// datacentre are not a hundred readers. Countries are the answer that hides this: a rented
    /// server in Singapore reports Singapore, truthfully, and reads as a Singaporean audience.
    /// </remarks>
    Network = 3,
}

/// <summary>
/// Where a site's visitors came from before they arrived.
/// </summary>
/// <remarks>
/// <para>
/// Counted per visitor rather than per page, on the same terms as <see cref="SiteLocationsQuery"/>
/// and for the same reason: where somebody came from is a fact about their arrival, and counting
/// it once per page would rank sources by how much the people they sent went on to read. Counted
/// within whoever the question is asked about, so a person is settled on one source on the same
/// terms as everybody is.
/// </para>
/// <para>
/// One visitor is settled on one source. Only the first page of a visit carries an address from
/// somewhere else — every page after it was reached from the site itself — so the site's own
/// address is excluded and whatever remains is the source for everything that visitor did. A
/// visitor who left, followed a link back from somewhere else and returned within the same day
/// has two sources and is credited to one of them; that is a limit of counting people rather than
/// arrivals, and is the same trade every other per-visitor figure on the dashboard makes.
/// </para>
/// <para>
/// A visitor whose arrival named nowhere is a row rather than an omission. Typing an address in,
/// opening a bookmark, following a link from an application, and arriving from a site that
/// withholds the address all look identical here, and on most sites they are together the largest
/// row on the list — so a list that quietly dropped them would make every share on it wrong.
/// </para>
/// </remarks>
public sealed record SiteSourcesQuery : AnalyticsQuery
{
    /// <summary>Most sources any one question may ask for.</summary>
    public const int MostSources = 100;

    /// <summary>Most characters a source's name may hold: a hostname's, the longest it can be.</summary>
    public const int LongestSourceName = 253;

    /// <summary>Asks for a slice of the sources in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="grouping">What each row stands for: a kind of source, a site, or an address.</param>
    /// <param name="siteDomain">
    /// The measured site's own address. Traffic from it and from anything below it is a reader
    /// moving between pages rather than a source, and takes no part.
    /// </param>
    /// <param name="limit">How many sources to return, at most <see cref="MostSources"/>.</param>
    /// <param name="offset">How many of the busiest sources to pass over first.</param>
    /// <param name="within">
    /// The source whose addresses are listed, as a list of sites names it. Required by
    /// <see cref="SourceGrouping.Address"/> and refused by every other grouping.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The site's own address is missing, or <paramref name="within"/> is missing where it is
    /// required, longer than a source's name can be, or given where it means nothing.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SiteSourcesQuery(
        TimeRange range,
        SourceGrouping grouping,
        string siteDomain,
        int limit,
        int offset = 0,
        string? within = null)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostSources);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        if (grouping == SourceGrouping.Address)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(within);

            if (within.Length > LongestSourceName)
            {
                throw new ArgumentException(
                    $"A source's name is at most {LongestSourceName} characters long.",
                    nameof(within));
            }
        }
        else if (within is not null)
        {
            throw new ArgumentException("Only a list of addresses is narrowed to one source.", nameof(within));
        }

        Grouping = grouping;
        SiteDomain = siteDomain;
        Limit = limit;
        Offset = offset;
        Within = within;
    }

    /// <summary>What each row stands for.</summary>
    public SourceGrouping Grouping { get; }

    /// <summary>
    /// The source whose addresses are listed, on a list of addresses; otherwise nothing.
    /// </summary>
    /// <remarks>
    /// Matched against the name a list of sites gives a source, which is either a catalogued name
    /// or the sending site's own address, so a reader opens a row and is shown what that row was
    /// made of. Bound as a value and never written into a statement: it reaches the engine from a
    /// request, and the name it matches was written by whoever visited the site.
    /// </remarks>
    public string? Within { get; }

    /// <summary>The measured site's own address, whose traffic is not a source.</summary>
    public string SiteDomain { get; }

    /// <summary>How many sources to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the busiest sources to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Whose arrivals are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// The crawlers among a window's visitors, by what each was and the name it went by.
/// </summary>
/// <remarks>
/// <para>
/// What the row of crawlers on a list of sources is made of: the same visitors, settled by the
/// same rules as <see cref="SiteSourcesQuery"/> asked about everybody, so the rows here add up to
/// that row. There is no question about people, since none of them is a crawler.
/// </para>
/// <para>
/// A crawler is counted under the verdict on its newest judged visit, the crawler name that
/// verdict carries and the company that confirmed it. The name is the catalogue's own spelling,
/// never text the visitor wrote, and the company is read from a confirmation alone: a crawler
/// nothing confirmed is counted under the name it gave, with no company, however plainly the name
/// belongs to one.
/// </para>
/// </remarks>
public sealed record SiteSourceCrawlersQuery : AnalyticsQuery
{
    /// <summary>Asks for the crawlers among a window's visitors.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="siteDomain">
    /// The measured site's own address, which the list of sources the crawlers are counted beside
    /// leaves out of every source.
    /// </param>
    /// <exception cref="ArgumentException">The site's own address is missing.</exception>
    public SiteSourceCrawlersQuery(TimeRange range, string siteDomain)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);

        SiteDomain = siteDomain;
    }

    /// <summary>The measured site's own address, whose traffic is not a source.</summary>
    public string SiteDomain { get; }
}

/// <summary>What one row of a source list stands for.</summary>
public enum SourceGrouping
{
    /// <summary>One row per sending site.</summary>
    Site = 1,

    /// <summary>
    /// One row per address a single source sent visitors from.
    /// </summary>
    /// <remarks>
    /// What a row on the list of sites is made of: the address the visitor's browser named, without
    /// a leading <c>www.</c>, with the path of the page the link was on after it and without
    /// whatever followed a question mark — that part is somebody else's site carrying somebody
    /// else's state. Most browsers name the site and not the page, so most rows are an address
    /// alone. Narrowed to one source by <see cref="SiteSourcesQuery.Within"/>.
    /// </remarks>
    Address = 2,

    /// <summary>
    /// One row per kind of source.
    /// </summary>
    /// <remarks>
    /// A closed set of five, from <see cref="SourceChannel"/>. It answers the question a list of
    /// hostnames cannot — how much of an audience search brings — which otherwise needs the reader
    /// to already know which of the names on the list are search engines and to add them up.
    /// </remarks>
    Kind = 3,
}

/// <summary>
/// How many of a site's audience were on each kind of device.
/// </summary>
/// <remarks>
/// <para>
/// Unpaged, because the answer is a closed set of five and there is nothing to page through. That
/// is the whole difference between this question and <see cref="SiteSoftwareQuery"/>: a browser is
/// one of an open and growing list, and a device is one of a handful the engine can name.
/// </para>
/// <para>
/// Counted per visitor, on the same terms as <see cref="SiteLocationsQuery"/> and for the same
/// reason, and within whoever the question is asked about: a person is settled on one device on
/// the same terms as everybody is.
/// </para>
/// </remarks>
/// <param name="Range">The window to count over.</param>
public sealed record SiteDeviceKindsQuery(TimeRange Range) : AnalyticsQuery(Range)
{
    /// <summary>Whose devices are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// One slice of the browsers or the operating systems a site's audience used, commonest first.
/// </summary>
/// <remarks>
/// Read a slice at a time on the same terms as <see cref="SitePagesQuery"/>, with the same total
/// ordering, so successive slices neither repeat a name nor skip one. Open-ended in a way the
/// device kinds are not: browsers are released, renamed and forked, and the engine's catalogue
/// grows with them. Counted per visitor within whoever the question is asked about, on the same
/// terms as the device kinds.
/// </remarks>
public sealed record SiteSoftwareQuery : AnalyticsQuery
{
    /// <summary>Most names any one question may ask for.</summary>
    public const int MostNames = 100;

    /// <summary>Asks for a slice of the software in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="grouping">Whether to group by browser or by operating system.</param>
    /// <param name="limit">How many names to return, at most <see cref="MostNames"/>.</param>
    /// <param name="offset">How many of the commonest names to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SiteSoftwareQuery(TimeRange range, SoftwareGrouping grouping, int limit, int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostNames);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        Grouping = grouping;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>What each row stands for.</summary>
    public SoftwareGrouping Grouping { get; }

    /// <summary>How many names to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the commonest names to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Whose software is counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>What one row of a software list stands for.</summary>
public enum SoftwareGrouping
{
    /// <summary>One row per browser family, without its version.</summary>
    Browser = 1,

    /// <summary>One row per operating system, without its version.</summary>
    OperatingSystem = 2,
}

/// <summary>
/// How a window's pages were actually read, across the whole site.
/// </summary>
/// <remarks>
/// <para>
/// Unpaged, because it is one answer about one window rather than a list.
/// </para>
/// <para>
/// Counted per reading — one reader on one page — rather than per report, because a page reports
/// its progress several times over as it is read and every one of those reports carries a running
/// total rather than an instalment. The largest of them is what that reading was worth.
/// </para>
/// <para>
/// Only the browser half of the measurement can observe any of this: a reporter on a site's own
/// server sees a page leave the building and nothing after that. So the answer carries how many
/// readings could be measured alongside how many there were, and the two are never conflated. A
/// site measured only from its server has nothing to say here, which is a different statement from
/// a site whose readers did nothing.
/// </para>
/// <para>
/// A reading of people is a reading the verdict on the visit covers; a page a person left open and
/// reported on after the engine had judged the visit is measured for everybody and not for people.
/// </para>
/// </remarks>
/// <param name="Range">The window to count over.</param>
public sealed record SiteEngagementQuery(TimeRange Range) : AnalyticsQuery(Range)
{
    /// <summary>Whose readings are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// One slice of a site's pages ranked by how they were read rather than by how often.
/// </summary>
/// <remarks>
/// Read a slice at a time on the same terms as <see cref="SitePagesQuery"/>, with the same total
/// ordering. Only pages at least one reading could be measured on appear: a page seen solely by a
/// reporter on the site's own server has nothing to say about how it was read, and a row of noughts
/// beside it would say something quite different from nothing.
/// </remarks>
public sealed record SitePageEngagementQuery : AnalyticsQuery
{
    /// <summary>Most pages any one question may ask for.</summary>
    public const int MostPages = 100;

    /// <summary>Asks for a slice of the pages in a window.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="ranking">What the list is ordered by.</param>
    /// <param name="limit">How many pages to return, at most <see cref="MostPages"/>.</param>
    /// <param name="offset">How many of the leading pages to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SitePageEngagementQuery(TimeRange range, EngagementRanking ranking, int limit, int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPages);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        Ranking = ranking;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>What the list is ordered by.</summary>
    public EngagementRanking Ranking { get; }

    /// <summary>How many pages to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the leading pages to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Whose readings rank the pages.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>What a page-engagement list is ordered by.</summary>
public enum EngagementRanking
{
    /// <summary>Longest typical attention first.</summary>
    Attention = 1,

    /// <summary>Furthest typical scroll depth first.</summary>
    Depth = 2,
}

/// <summary>
/// What a visit is, for the questions that have to rebuild them.
/// </summary>
/// <remarks>
/// <para>
/// Visits are not stored. They are the standard grouping — one visitor's activity up to the first
/// silence longer than the idle timeout — worked out on the way out, so what counts as one is part
/// of the question rather than a property of a table.
/// </para>
/// <para>
/// A visit still under way is left out of every answer these produce. Its pages are still
/// arriving, so counting it would report a reader who is two pages into a long article as somebody
/// who read one page and left — and on a quiet site that alone would decide the number.
/// </para>
/// </remarks>
/// <param name="IdleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
/// <param name="SettledBefore">
/// A visit whose last activity falls at or after this instant is still under way. The caller sets
/// it an idle timeout behind the present moment, which is the point at which falling silent has
/// been observed rather than assumed.
/// </param>
public readonly record struct VisitBoundaries(TimeSpan IdleTimeout, DateTimeOffset SettledBefore);

/// <summary>
/// How a window's finished visits were shaped.
/// </summary>
/// <remarks>
/// Unpaged: three figures about one window rather than a list. Answered from activity rather than
/// from stored verdicts, so it keeps step with the headline totals instead of trailing them the
/// way <see cref="TrafficBreakdownQuery"/> does — what a visit was is a slower question than how
/// many there were. Asked of people alone, the activity is narrowed to the reports the verdicts
/// on people cover before it is grouped, so each rebuilt visit is the visit the engine judged; a
/// visit dropped only widens the silence either side of it.
/// </remarks>
/// <param name="Range">The window to count over, by when each visit began.</param>
/// <param name="Boundaries">What counts as one visit, and which ones have finished.</param>
public sealed record SiteVisitShapeQuery(TimeRange Range, VisitBoundaries Boundaries) : AnalyticsQuery(Range)
{
    /// <summary>Whose visits are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// One slice of the pages a window's visits began or ended on, commonest first.
/// </summary>
/// <remarks>
/// Counted per visit rather than per page view: an arrival is a thing that happens once however
/// many times the page is read afterwards. Read a slice at a time on the same terms as
/// <see cref="SitePagesQuery"/>, with the same total ordering. Asked of people alone, the activity
/// is narrowed to the reports the verdicts on people cover before it is grouped, on the same terms
/// as <see cref="SiteVisitShapeQuery"/>.
/// </remarks>
public sealed record SiteVisitFlowQuery : AnalyticsQuery
{
    /// <summary>Most pages any one question may ask for.</summary>
    public const int MostPages = 100;

    /// <summary>Asks for a slice of the pages in a window.</summary>
    /// <param name="range">The window to count over, by when each visit began.</param>
    /// <param name="boundaries">What counts as one visit, and which ones have finished.</param>
    /// <param name="position">Whether to count where visits began or where they ended.</param>
    /// <param name="limit">How many pages to return, at most <see cref="MostPages"/>.</param>
    /// <param name="offset">How many of the commonest pages to pass over first.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds, or the offset is negative.</exception>
    public SiteVisitFlowQuery(
        TimeRange range,
        VisitBoundaries boundaries,
        VisitPosition position,
        int limit,
        int offset = 0)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPages);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        Boundaries = boundaries;
        Position = position;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>What counts as one visit, and which ones have finished.</summary>
    public VisitBoundaries Boundaries { get; }

    /// <summary>Which end of a visit each row stands for.</summary>
    public VisitPosition Position { get; }

    /// <summary>How many pages to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the commonest pages to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Whose visits are counted.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>Which end of a visit a page list stands for.</summary>
public enum VisitPosition
{
    /// <summary>The page each visit began on.</summary>
    Entry = 1,

    /// <summary>The last page each visit reached.</summary>
    Exit = 2,
}

/// <summary>
/// The pages one visit went through, in the order it went through them.
/// </summary>
/// <remarks>
/// <para>
/// Answered from activity on demand rather than stored beside the verdict. A verdict is the one
/// thing that cannot be worked out again, and a journey is the opposite: it is exactly what the
/// events say, so keeping a second copy of it would only create something that could disagree with
/// them. It also means the whole journey is available rather than the opening the classifier was
/// handed, which is capped because one sweep can ask for tens of thousands of pages.
/// </para>
/// <para>
/// Activity is read forward from where the visit began, for as long as one visit may be followed.
/// A visit that outlasts that has already gone far past the number of steps any one answer
/// carries.
/// </para>
/// </remarks>
public sealed record SiteVisitJourneyQuery : AnalyticsQuery
{
    /// <summary>Most steps any one question may ask for.</summary>
    /// <remarks>
    /// A sweep's journey is thousands of pages long and nobody reads it; what the reader wants
    /// from one is its shape, which the opening gives them. The visit's own page count is exact
    /// and is reported beside it, so a journey that was cut short says so.
    /// </remarks>
    public const int MostSteps = 200;

    /// <summary>How far forward a visit is followed from where it began.</summary>
    /// <remarks>
    /// <see cref="VisitorKeys.LongestVisit"/>, because that is how long a visit can be rather than
    /// how far anybody chose to look.
    /// </remarks>
    public static readonly TimeSpan LongestVisit = VisitorKeys.LongestVisit;

    /// <summary>Asks for the pages one visit went through.</summary>
    /// <param name="visit">Which visit.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="siteDomain">The measured site's own address, so it is never one of its own sources.</param>
    /// <param name="limit">How many steps to return, at most <see cref="MostSteps"/>.</param>
    /// <exception cref="ArgumentException">The site's address is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds.</exception>
    public SiteVisitJourneyQuery(VisitKey visit, TimeSpan idleTimeout, string siteDomain, int limit)
        : base(new TimeRange(visit.StartedAt, visit.StartedAt + LongestVisit))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostSteps);

        Visit = visit;
        IdleTimeout = idleTimeout;
        SiteDomain = siteDomain;
        Limit = limit;
    }

    /// <summary>Which visit.</summary>
    public VisitKey Visit { get; }

    /// <summary>How long a visitor may be quiet before their next activity is a new visit.</summary>
    public TimeSpan IdleTimeout { get; }

    /// <summary>
    /// The measured site's own address.
    /// </summary>
    /// <remarks>
    /// Read from the site catalogue rather than from the request, on the same terms as
    /// <see cref="SiteSourcesQuery.SiteDomain"/>: it decides which referrer counts as somewhere
    /// else, and a caller who could name it could decide what a visit is said to have come from.
    /// </remarks>
    public string SiteDomain { get; }

    /// <summary>How many steps to return.</summary>
    public int Limit { get; }
}

/// <summary>
/// Visits grouped by what the engine concluded generated them.
/// </summary>
/// <remarks>
/// Answered from stored verdicts rather than from raw activity, because what generated a visit is
/// a property of the whole visit and is not knowable one request at a time. Only visits that have
/// been judged appear, so a window that reaches into the last half-hour reports less than the
/// headline totals do — which the interface states rather than papers over.
/// </remarks>
/// <param name="Range">The window to group over, by when each visit began.</param>
public sealed record TrafficBreakdownQuery(TimeRange Range) : AnalyticsQuery(Range);

/// <summary>
/// Judged visits counted by what generated them, bucket by bucket across a window.
/// </summary>
/// <remarks>
/// <para>
/// The same population as <see cref="TrafficBreakdownQuery"/>, cut along a second axis, so the two
/// agree by construction: summing every bucket of every category gives the breakdown's own totals
/// for the same window.
/// </para>
/// <para>
/// A visit is counted whole, in the bucket it began in, however long it went on for. Spreading one
/// across the buckets it touched would need the activity behind it rebuilt, and would report a
/// visit that ran from a quarter to nine until half past as two visits — which is not a thing that
/// happened.
/// </para>
/// </remarks>
/// <param name="Range">The window to count over, by when each visit began.</param>
/// <param name="Granularity">Bucket size.</param>
public sealed record TrafficSeriesQuery(TimeRange Range, TimeGranularity Granularity)
    : AnalyticsQuery(Range);

/// <summary>
/// The judged visits AI crawlers made, by the company that confirmed each and the name each gave.
/// </summary>
/// <remarks>
/// <para>
/// The same population as <see cref="TrafficBreakdownQuery"/>, narrowed to its two kinds of AI
/// crawler and cut by who they were, so the visits here add up to that breakdown's own counts for
/// those two kinds over the same window.
/// </para>
/// <para>
/// A company is named only where it confirmed the visit — the address it came from is one the
/// company publishes as its crawlers', or answers to a name in the company's own domain — which is
/// the only way a verdict reaches
/// <see cref="Dewiride.Analytics.Classification.TrafficCategory.KnownAiCrawler"/>. A visit that merely
/// used a company's crawler name is counted under that name and never under the company, because a
/// name is one line of text the visitor wrote.
/// </para>
/// </remarks>
/// <param name="Range">The window to count over, by when each visit began.</param>
public sealed record AiCrawlerVisitsQuery(TimeRange Range) : AnalyticsQuery(Range);

/// <summary>
/// Individual visits with the evidence behind each verdict, newest first.
/// </summary>
/// <remarks>
/// <para>
/// What the caller narrowed to is one value rather than a property per dimension, because a
/// narrowing is one question — "show me these visits" — and splitting it across this question's own
/// surface would leave every caller and every statement free to handle half of it.
/// </para>
/// <para>
/// What counts as one visit, and which address is the site's own, are needed by every shape of
/// the question, because every row carries what the visit was. Which statement answers this
/// question is the compiler's decision rather than the caller's, and a question that could arrive
/// half filled in would leave every caller guessing which half.
/// </para>
/// </remarks>
public sealed record JudgedSessionsQuery : AnalyticsQuery
{
    /// <summary>
    /// Most visits any one question may ask for.
    /// </summary>
    /// <remarks>
    /// Each visit carries its whole evidence list, so this bounds the answer's size rather than
    /// merely its length. Nobody reads five hundred visits at once either.
    /// </remarks>
    public const int MostSessions = 500;

    /// <summary>Asks for judged visits in a window, newest first, one slice at a time.</summary>
    /// <param name="range">The window to look in, by when each visit began.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="siteDomain">The measured site's own address, so it is never one of its own sources.</param>
    /// <param name="limit">How many visits to return, at most <see cref="MostSessions"/>.</param>
    /// <param name="offset">How many of the most recent visits to pass over first.</param>
    /// <exception cref="ArgumentException">The site's address is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The limit is not between one and the maximum, or the offset is negative.
    /// </exception>
    public JudgedSessionsQuery(
        TimeRange range,
        TimeSpan idleTimeout,
        string siteDomain,
        int limit,
        int offset = 0)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostSessions);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        IdleTimeout = idleTimeout;
        SiteDomain = siteDomain;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>How long a visitor may be quiet before their next activity is a new visit.</summary>
    /// <remarks>
    /// Read where the narrowing asks about the activity behind a verdict, because that activity has
    /// to be rebuilt into visits before any of it can be compared against anything.
    /// </remarks>
    public TimeSpan IdleTimeout { get; }

    /// <summary>
    /// The measured site's own address.
    /// </summary>
    /// <remarks>
    /// Read from the site catalogue rather than from the request, on the same terms as
    /// <see cref="SiteVisitJourneyQuery.SiteDomain"/>: it decides which referrer counts as somewhere
    /// else, and a caller who could name it could decide what a visit is said to have come from.
    /// </remarks>
    public string SiteDomain { get; }

    /// <summary>How many visits to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the most recent visits to pass over first.</summary>
    public int Offset { get; }

    /// <summary>What to leave out, or nothing asked for, which is every visit the window holds.</summary>
    public VisitNarrowing Narrowing { get; init; } = VisitNarrowing.Nothing;
}

/// <summary>
/// What each detail of a period's judged visits actually held, counted per visit.
/// </summary>
/// <remarks>
/// <para>
/// Asked so that a reader is offered the values their own traffic holds rather than a list of every
/// country in the world. Six of the nine are open sets with no list to offer at all — nobody can
/// guess whether a search engine is recorded as <c>Google</c>, <c>google</c> or <c>google.com</c> —
/// so without this the filters those details need could not be built honestly.
/// </para>
/// <para>
/// Counted per visit, because a visit is what the list it narrows is made of. Counting reports
/// instead would offer a value promising four hundred visits and hand back ninety.
/// </para>
/// <para>
/// It describes the whole period rather than what is left after the rest of the narrowing, which is
/// the ground the conclusions have always been counted on. Conditioning it on everything else asked
/// for would give the answer as many shapes as the question and double the cost of every change a
/// reader makes to it.
/// </para>
/// </remarks>
public sealed record SiteVisitFacetsQuery : AnalyticsQuery
{
    /// <summary>
    /// Most values any one detail offers.
    /// </summary>
    /// <remarks>
    /// The commonest of them, because a busy site's pages run into thousands and a list nobody can
    /// reach the bottom of is not a choice. Deliberately more than
    /// <see cref="VisitNarrowing.MostValues"/>, which bounds what may be picked rather than what
    /// may be looked through.
    /// </remarks>
    public const int MostValues = 100;

    /// <summary>Asks what each detail of a window's judged visits held.</summary>
    /// <param name="range">The window to look in, by when each visit began.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="siteDomain">The measured site's own address, so it is never one of its own sources.</param>
    /// <exception cref="ArgumentException">The site's address is missing.</exception>
    public SiteVisitFacetsQuery(TimeRange range, TimeSpan idleTimeout, string siteDomain)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);

        IdleTimeout = idleTimeout;
        SiteDomain = siteDomain;
    }

    /// <summary>How long a visitor may be quiet before their next activity is a new visit.</summary>
    public TimeSpan IdleTimeout { get; }

    /// <summary>The measured site's own address, read from the site catalogue and never from a request.</summary>
    public string SiteDomain { get; }
}

/// <summary>
/// The advertising campaigns a window's judged visits arrived from, busiest first, each with what
/// its visits were concluded to be.
/// </summary>
/// <remarks>
/// <para>
/// A campaign is an advert somebody paid for: a click carrying an advertising network's own
/// identifier, or a link whose medium marks it as paid, by the rule the most widely used analytics
/// tool sorts its paid channels with. A newsletter, a shared post or a link an assistant tagged with
/// where it came from names a campaign in the same words, and is still not one — those visits are
/// somewhere a visitor came from, and the list of where visitors came from already counts them.
/// </para>
/// <para>
/// A visit's campaign is the first advert any page view in it named. Somebody who arrived from an
/// advert and then followed a tagged link on the site itself arrived from the advert, and a visit
/// is counted under one campaign however many its pages named. It is the first page view naming
/// one rather than the page the visit opened at, because where both the site's server and the
/// visitor's browser reported the same arrival, the copy that stands for it may be the server's —
/// which is told the path alone.
/// </para>
/// <para>
/// Only judged visits take part, on the same terms as <see cref="TrafficBreakdownQuery"/>. What a
/// campaign brought is asked because the visits behind it may not be people, so a count that
/// included visits nobody has judged yet could not say what any of them were; a window reaching
/// into the last half-hour reports less than the headline totals do, as every answer drawn from
/// verdicts does.
/// </para>
/// <para>
/// The visits no advert brought are counted too, as one answer beside the list rather than as a row
/// on it, so a reader can see what share of a window advertising brought at all. An edition that
/// reads no campaigns stores none, and every visit it holds is among those.
/// </para>
/// <para>
/// A campaign's names were written by whoever made the link, sometimes anybody at all, so the list
/// is cut at <see cref="MostCampaigns"/> however many names a window holds. The order is total —
/// busiest first, and the names themselves break a tie — so the same window always lists the same
/// campaigns.
/// </para>
/// </remarks>
public sealed record SiteCampaignsQuery : AnalyticsQuery
{
    /// <summary>Most campaigns any one question may ask for.</summary>
    public const int MostCampaigns = 50;

    /// <summary>Asks for the busiest campaigns in a window.</summary>
    /// <param name="range">The window to count over, by when each visit began.</param>
    /// <param name="idleTimeout">How long a visitor may be quiet before their next activity is a new visit.</param>
    /// <param name="limit">How many campaigns to return, at most <see cref="MostCampaigns"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds.</exception>
    public SiteCampaignsQuery(TimeRange range, TimeSpan idleTimeout, int limit)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostCampaigns);

        IdleTimeout = idleTimeout;
        Limit = limit;
    }

    /// <summary>How long a visitor may be quiet before their next activity is a new visit.</summary>
    public TimeSpan IdleTimeout { get; }

    /// <summary>How many campaigns to return.</summary>
    public int Limit { get; }
}

/// <summary>
/// Everyone seen on a site in the last stretch of minutes, with what each of them did in it.
/// </summary>
/// <remarks>
/// <para>
/// The unit here is a visitor over a fixed trailing window, not a visit, and that is the whole
/// shape of it. A visit is over once it has been quiet for an idle timeout, and a report about a
/// page belongs to the visit that page was arrived at in however long the silence before it — so a
/// tab dismissed the next morning reopens a visit hours after its reader left, and a reader with an
/// old tab open has two visits running at once. Either would be counted as somebody who is here.
/// Asking instead which visitors opened a page in the last few minutes has none of that: it is one
/// row per visitor, it is exactly the question a reader is asking, and it needs no visit boundaries
/// to answer.
/// </para>
/// <para>
/// Opened a page, and not merely reported something. A page left on a screen reports for as long as
/// it stays there — through the night, and on under the next day's key, where no visit is ever made
/// of it — and somebody whose only news is that is somebody who was here. What a visitor who did
/// open one reported about a page opened earlier still counts for them.
/// </para>
/// <para>
/// Nothing is read from outside the window, which is what separates this from every other
/// reconstruction in the vocabulary. Those rebuild a visit and so must reach back to where it
/// began; this one describes a stretch of minutes and a report outside it is not part of that
/// description. It is also what makes the question cheap enough to ask over and over.
/// </para>
/// <para>
/// A page here is a page the visitor was on during the window, counted once however many reports
/// described it. Somebody who returns to a page they were already on is not counted a second time,
/// because there are no visit boundaries in this answer to make "again" mean anything.
/// </para>
/// </remarks>
public sealed record SiteLiveVisitorsQuery : AnalyticsQuery
{
    /// <summary>
    /// Most visitors any one reading carries back.
    /// </summary>
    /// <remarks>
    /// A sweep can put hundreds of visitors on a site inside a few minutes, and each one carries
    /// the evidence a conclusion is reached from. This bounds one answer; how many there were is
    /// counted separately and exactly, so a reading that could not list everybody still says how
    /// many there are.
    /// </remarks>
    public const int MostVisitors = 100;

    /// <summary>
    /// Most pages carried back for any one visitor.
    /// </summary>
    /// <remarks>
    /// The evidence a conclusion is reached from includes what was asked for, so the pages travel
    /// with the visitor rather than being fetched again. A sweep can ask for thousands inside the
    /// window, and carrying all of them would let one visitor decide how much memory answering
    /// takes. The count of pages stays exact.
    /// </remarks>
    public const int MostRequests = 500;

    /// <summary>Asks who has been on a site in the last stretch of minutes.</summary>
    /// <param name="range">The stretch of minutes, ending at the present moment.</param>
    /// <param name="siteDomain">The measured site's own address, so it is never one of its own sources.</param>
    /// <param name="limit">How many visitors to carry back, at most <see cref="MostVisitors"/>.</param>
    /// <exception cref="ArgumentException">The site's address is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds.</exception>
    public SiteLiveVisitorsQuery(TimeRange range, string siteDomain, int limit)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostVisitors);

        SiteDomain = siteDomain;
        Limit = limit;
    }

    /// <summary>
    /// The measured site's own address.
    /// </summary>
    /// <remarks>
    /// Read from the site catalogue rather than from the request, on the same terms as
    /// <see cref="SiteVisitJourneyQuery.SiteDomain"/>: it decides which referrer counts as somewhere
    /// else, and a caller who could name it could decide what a visit is said to have come from.
    /// </remarks>
    public string SiteDomain { get; }

    /// <summary>How many visitors to carry back.</summary>
    public int Limit { get; }
}

/// <summary>
/// How much of a site was read in each minute of the last stretch of them, and how much of it by the
/// visitors each kind of site sent.
/// </summary>
/// <remarks>
/// <para>
/// Counted over the whole window rather than over the visitors an answer had room for, so the
/// picture is of the site and not of a hundred of its readers. Every minute the window covers comes
/// back, including the ones nothing happened in, because a gap in a drawing is a fact about the
/// site and filling it in afterwards would be the reader's own arithmetic.
/// </para>
/// <para>
/// What sent a visitor is read as <see cref="SiteLiveVisitorsQuery"/> reads it, so the minutes kept to
/// one kind of site are the pages of exactly the visitors that kind is counted for (ADR 0082).
/// </para>
/// </remarks>
public sealed record SiteLiveActivityQuery : AnalyticsQuery
{
    /// <summary>Asks how much of a site was read in each minute of the last stretch of them.</summary>
    /// <param name="range">The stretch of minutes, ending at the present moment.</param>
    /// <param name="siteDomain">The measured site's own address, so it is never one of its own sources.</param>
    /// <exception cref="ArgumentException">The site's address is missing.</exception>
    public SiteLiveActivityQuery(TimeRange range, string siteDomain)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteDomain);

        SiteDomain = siteDomain;
    }

    /// <summary>
    /// The measured site's own address.
    /// </summary>
    /// <remarks>
    /// Read from the site catalogue rather than from the request, on the terms of
    /// <see cref="SiteLiveVisitorsQuery.SiteDomain"/>.
    /// </remarks>
    public string SiteDomain { get; }
}

/// <summary>
/// The pages a site's visitors are on at this moment, the one holding most visitors first.
/// </summary>
/// <remarks>
/// Each visitor is placed on one page — the one their most recent report named, which is the page
/// the row listing them prints — and the pages are counted by how many visitors stand on each. So
/// the visitors across every page add up to the visitors seen, because it is the same population
/// placed rather than a second count taken on other terms, and a page one visitor reloaded twenty
/// times holds one visitor. How often pages were delivered is
/// <see cref="SiteLiveActivityQuery"/>'s question.
/// </remarks>
public sealed record SiteLivePagesQuery : AnalyticsQuery
{
    /// <summary>Most pages any one reading carries back.</summary>
    /// <remarks>
    /// A short list read at a glance rather than a site map. Somebody who wants the whole picture
    /// of a period has a screen for it. A list cut short falls short of the visitors seen by exactly
    /// the visitors on the pages it left out, which a screen can say without a further figure.
    /// </remarks>
    public const int MostPages = 25;

    /// <summary>Asks which pages visitors are on.</summary>
    /// <param name="range">The stretch of minutes, ending at the present moment.</param>
    /// <param name="limit">How many pages to carry back, at most <see cref="MostPages"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds.</exception>
    public SiteLivePagesQuery(TimeRange range, int limit)
        : base(range)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPages);

        Limit = limit;
    }

    /// <summary>How many pages to carry back.</summary>
    public int Limit { get; }
}

/// <summary>
/// The pages one visitor has been on in the last stretch of minutes, in the order they reached
/// them.
/// </summary>
/// <remarks>
/// <para>
/// A separate question from <see cref="SiteVisitJourneyQuery"/> rather than a narrowing of it, and
/// the three reasons are the same three that made the visitor list its own question. The journey is
/// read from where a visit began to as long as one may last, and clamped to the instant a verdict
/// was reached — which for a visit still under way is no upper bound at all until a verdict appears
/// and snaps it back. It reads forward with no reach-back, so a departure arriving from a stale tab
/// is folded into whichever visit last arrived at that page and can print an hour of reading against
/// a page opened three minutes ago. And its page count comes from a different question over a
/// different window, so a live panel built on it would say "three of four pages" for a reason that
/// is nothing but a difference in timing.
/// </para>
/// <para>
/// This asks about the stretch of minutes the visitor's row was drawn from — the caller carries
/// that reading's instant back, and the reach from it is the same — so what it shows and what the
/// list said are one reading of one window even when a beat has passed between them. A page is a
/// page the visitor was on during it, counted once, which is exactly what the list counted — so
/// the steps and the count agree by construction rather than by hope.
/// </para>
/// <para>
/// Nothing is established about the visitor here. The list already carries where they were, what
/// they were reading on and who sent them, settled over the same minutes; asking a second time
/// would be a second reading taken moments later, free to disagree with the row it was opened from.
/// </para>
/// </remarks>
public sealed record SiteLiveTrailQuery : AnalyticsQuery
{
    /// <summary>Most steps any one reading carries back.</summary>
    /// <remarks>
    /// A sweep asks for thousands of pages inside half an hour and nobody reads a list that long;
    /// what somebody wants from one is its shape. The visitor's own page count is exact and is
    /// reported beside it, so a trail that was cut short says so.
    /// </remarks>
    public const int MostSteps = 200;

    /// <summary>Asks what one visitor has been doing.</summary>
    /// <param name="range">The stretch of minutes the row was drawn from.</param>
    /// <param name="visitorKey">
    /// The visitor, as the reading of who is here named them — after both halves of the measurement
    /// were folded onto one key, which is the only spelling that finds anybody.
    /// </param>
    /// <param name="limit">How many steps to carry back, at most <see cref="MostSteps"/>.</param>
    /// <exception cref="ArgumentException">The visitor key is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside its bounds.</exception>
    public SiteLiveTrailQuery(TimeRange range, string visitorKey, int limit)
        : base(range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(visitorKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostSteps);

        VisitorKey = visitorKey;
        Limit = limit;
    }

    /// <summary>Whose activity to read.</summary>
    public string VisitorKey { get; }

    /// <summary>How many steps to carry back.</summary>
    public int Limit { get; }
}

/// <summary>
/// A website's whole record, month by month: every month from the first it has a record of to the
/// one running now, and what was kept of each.
/// </summary>
/// <remarks>
/// <para>
/// The one question answered from the months kept after their reports rather than from the reports
/// themselves, which is what lets it reach back further than the twelve months a report is kept.
/// It carries no figure for a month that was never kept — the month running now, a month not yet
/// counted, a month whose reports went before it could be — and leaves the caller to answer those
/// from the reports, where they are still held, or to say they are missing.
/// </para>
/// <para>
/// Asked of people alone it reads the figures kept for them beside everybody's, on the same row and
/// from the same count.
/// </para>
/// </remarks>
public sealed record KeptMonthsQuery : AnalyticsQuery
{
    /// <summary>
    /// Asks for the record as it stands at a moment.
    /// </summary>
    /// <param name="asOf">The moment, which decides which month is the one running now.</param>
    public KeptMonthsQuery(DateTimeOffset asOf)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
    }

    /// <summary>Who the kept figures are about.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// The pages delivered at each of a set of paths over a window: the views of a website's posts.
/// </summary>
/// <remarks>
/// <para>
/// Counted by the arithmetic of <see cref="SitePagesQuery"/> over the whole window and kept to the paths
/// asked about, so a post's views are its row on the dashboard's list of pages. Asked of people alone,
/// it is the same arithmetic over the reports the verdicts on people cover.
/// </para>
/// <para>
/// The paths are the website's own, read from its sitemap, which whoever runs the website writes. They
/// never become part of a statement or a value bound to one: they are what the answer is kept to.
/// </para>
/// </remarks>
public sealed record PostViewsQuery : AnalyticsQuery
{
    /// <summary>
    /// Most paths one question may name: every page a website's sitemap may be read for — fifty thousand
    /// unless an installation raises it, and a million at the most it may — and where each of them landed.
    /// </summary>
    /// <remarks>
    /// This bounds what may be asked, not what the store is sent: the statement is the same whether one
    /// path is asked about or all of them.
    /// </remarks>
    public const int MostPaths = 2_000_000;

    /// <summary>Asks how many pages were delivered at each of a set of paths.</summary>
    /// <param name="range">The window to count over.</param>
    /// <param name="paths">The paths, at least one and at most <see cref="MostPaths"/>.</param>
    /// <exception cref="ArgumentException">No path was given.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More paths than <see cref="MostPaths"/>.</exception>
    public PostViewsQuery(TimeRange range, ImmutableArray<string> paths)
        : base(range)
    {
        if (paths.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Ask about at least one path.", nameof(paths));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(paths.Length, MostPaths);

        Paths = paths;
    }

    /// <summary>The paths, as the collector stores them.</summary>
    public ImmutableArray<string> Paths { get; }

    /// <summary>Who the pages were delivered to.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// The months a website's posts were kept for: one row per month, counted with the month's totals and
/// kept as long as they are.
/// </summary>
/// <remarks>
/// The months, and nothing of what was kept of them, which is what decides where a post's views stop
/// being read from what was kept and begin to be counted from the reports.
/// </remarks>
public sealed record KeptPostMonthsQuery : AnalyticsQuery
{
    /// <summary>
    /// Asks for the months as they stand at a moment.
    /// </summary>
    /// <param name="asOf">The moment, which decides which month is the one running now.</param>
    public KeptPostMonthsQuery(DateTimeOffset asOf)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
    }
}

/// <summary>
/// The pages delivered at each path kept for a website's posts, added up over every month kept before
/// a month.
/// </summary>
/// <remarks>
/// Each month is read as its newest count. Every path is read whether or not the website still lists a
/// post at it, since a month keeps the posts it was counted for; which of them are posts now is for
/// the caller to say. Asked of people alone, it reads the figures kept for them beside everybody's.
/// </remarks>
public sealed record KeptPostViewsQuery : AnalyticsQuery
{
    /// <summary>
    /// Asks for the views kept before a month.
    /// </summary>
    /// <param name="asOf">The moment the record is read at.</param>
    /// <param name="before">The first of the first month not to read: where views begin to be counted from the reports.</param>
    public KeptPostViewsQuery(DateTimeOffset asOf, DateOnly before)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
        Before = before;
    }

    /// <summary>The first of the first month not to read.</summary>
    public DateOnly Before { get; }

    /// <summary>Who the kept figures are about.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// The paths one post is read at: its own, and where its page landed where that counts for it.
/// </summary>
/// <remarks>
/// <para>
/// The two questions about one post are the only questions that bind a post's paths to a statement, and
/// these are the rules they bind them under. The paths are the control plane's, read from the row the
/// website's sitemap made, and never the ones a request named: a request finds a post by its path, and
/// what is asked of the store is the path that row holds.
/// </para>
/// <para>
/// One or two values, compared with the paths the store holds only after both halves of the measurement
/// have been reconciled, so a post's figure is its row on the list of pages and never a count of the
/// reports that happened to name it.
/// </para>
/// </remarks>
public static class PostPaths
{
    /// <summary>Most paths one post is read at: its own, and where its page landed.</summary>
    public const int Most = 2;

    /// <summary>
    /// Checks the paths a question about one post is asked about.
    /// </summary>
    /// <param name="paths">The paths.</param>
    /// <param name="parameterName">The name the caller gave them, for the refusal.</param>
    /// <returns>The paths, unchanged.</returns>
    /// <exception cref="ArgumentException">No path was given, or one of them is missing or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More paths than <see cref="Most"/>.</exception>
    internal static ImmutableArray<string> Checked(ImmutableArray<string> paths, string parameterName)
    {
        if (paths.IsDefaultOrEmpty || paths.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("Ask about a post by its path, and where it landed.", parameterName);
        }

        if (paths.Length > Most)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                paths.Length,
                "Ask about a post by its own path and where it landed, and nothing more.");
        }

        return paths;
    }
}

/// <summary>
/// One post's page views, bucketed over time.
/// </summary>
/// <remarks>
/// <para>
/// The website's series of page views (<see cref="TimeSeriesQuery"/>) kept to the paths one post is read
/// at, once both halves of the measurement have been reconciled across the whole window. So each bucket
/// is the post's row on the list of pages for that bucket, and a server's report of the post is still
/// told whose it was by the browser that echoed another page of the same visit.
/// </para>
/// <para>
/// Unlike <see cref="PostViewsQuery"/>, the paths are bound to the statement, on the terms
/// <see cref="PostPaths"/> sets.
/// </para>
/// </remarks>
public sealed record PostSeriesQuery : AnalyticsQuery
{
    /// <summary>Asks how many pages were delivered at one post in each bucket of a window.</summary>
    /// <param name="range">The window to cover.</param>
    /// <param name="granularity">Bucket size.</param>
    /// <param name="paths">The paths the post is read at, at least one and at most <see cref="PostPaths.Most"/>.</param>
    /// <exception cref="ArgumentException">No path was given, or one of them is missing or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More paths than <see cref="PostPaths.Most"/>.</exception>
    public PostSeriesQuery(TimeRange range, TimeGranularity granularity, ImmutableArray<string> paths)
        : base(range)
    {
        Granularity = granularity;
        Paths = PostPaths.Checked(paths, nameof(paths));
    }

    /// <summary>Bucket size.</summary>
    public TimeGranularity Granularity { get; }

    /// <summary>The paths the post is read at, as the website's sitemap row holds them.</summary>
    public ImmutableArray<string> Paths { get; }

    /// <summary>Who the pages were delivered to.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// Every month a website's posts were kept for, with what one post was read in it.
/// </summary>
/// <remarks>
/// <para>
/// Each month is read as its newest count, and the post's paths are picked out of that count, so a
/// month in which nobody read the post is a month with nothing at its paths rather than a month left
/// out. Every month comes back, which also says which months the website's posts were kept for.
/// </para>
/// <para>
/// The paths are bound on the terms <see cref="PostPaths"/> sets. Asked of people alone, it reads the
/// figures kept for them beside everybody's.
/// </para>
/// </remarks>
public sealed record KeptMonthsOfPostQuery : AnalyticsQuery
{
    /// <summary>
    /// Asks for the months as they stand at a moment.
    /// </summary>
    /// <param name="asOf">The moment, which decides which month is the one running now.</param>
    /// <param name="paths">The paths the post is read at, at least one and at most <see cref="PostPaths.Most"/>.</param>
    /// <exception cref="ArgumentException">No path was given, or one of them is missing or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More paths than <see cref="PostPaths.Most"/>.</exception>
    public KeptMonthsOfPostQuery(DateTimeOffset asOf, ImmutableArray<string> paths)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
        Paths = PostPaths.Checked(paths, nameof(paths));
    }

    /// <summary>The paths the post is read at, as the website's sitemap row holds them.</summary>
    public ImmutableArray<string> Paths { get; }

    /// <summary>Who the kept figures are about.</summary>
    public Population Population { get; init; } = Population.Everybody;
}

/// <summary>
/// The months a website's busiest pages were kept for, and whether each of them left any page out.
/// </summary>
/// <remarks>
/// <para>
/// The months, and nothing of the pages kept in them, which is what decides where the views of a
/// website's pages stop being read from what was kept and begin to be counted from the reports.
/// </para>
/// <para>
/// Whether a month left a page out is read for everybody and for the people at once, on one row, so the
/// question has one shape whoever it is asked for, and the caller takes the one it needs.
/// </para>
/// </remarks>
public sealed record KeptPageMonthsQuery : AnalyticsQuery
{
    /// <summary>
    /// Asks for the months as they stand at a moment.
    /// </summary>
    /// <param name="asOf">The moment, which decides which month is the one running now.</param>
    public KeptPageMonthsQuery(DateTimeOffset asOf)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
    }
}

/// <summary>
/// One slice of every page of a website, with its views across the website's whole record, most viewed
/// first.
/// </summary>
/// <remarks>
/// <para>
/// A page's views are put together as a post's are: what was kept of each month before the first one
/// answered from its reports, and the reports themselves from there to the present, counted by the
/// arithmetic of <see cref="SitePagesQuery"/>. So in the month running now a page has the views the list of
/// pages gives it, and before it the views kept for it — none for a month that did not keep it.
/// </para>
/// <para>
/// A search is the words somebody typed, each made into what a path is compared with. Every one of them has
/// to be found in a page's path, or in the path as it reads with its escaped letters written out, whatever
/// their case. The words are bound to the statement as values and never written into it.
/// </para>
/// <para>
/// The ordering is total — most viewed first, and the path breaks a tie — so successive slices neither repeat
/// a page nor skip one. Only the <see cref="MostListed"/> most viewed pages that match can be listed: a slice
/// further along than they reach, like one past the end, has nothing in it. Every slice, those included, comes
/// back with how many match and the most viewed of them.
/// </para>
/// </remarks>
public sealed record AllPagesQuery : AnalyticsQuery
{
    /// <summary>Most pages any one question may ask for.</summary>
    public const int MostPages = 100;

    /// <summary>
    /// Most of the pages that match that can be listed, the most viewed of them: how far along the list any
    /// slice can reach.
    /// </summary>
    /// <remarks>
    /// The pages before a slice are gathered with it, most viewed first, so a slice further along holds more of
    /// them while it is read. Bounded, what a reading holds of them stays bounded however many pages a month was
    /// asked for at, the made-up ones a flood of requests invents included; numbering every page that matches
    /// would hold all of them at once, in memory that cannot spill to disk.
    /// </remarks>
    public const int MostListed = 10_000;

    /// <summary>
    /// Most words one search may hold: as many as a search as long as one may be can hold, each a letter
    /// with a space after it.
    /// </summary>
    public const int MostWords = 50;

    /// <summary>
    /// Asks for a slice of every page of a website.
    /// </summary>
    /// <param name="asOf">The moment the record is read at.</param>
    /// <param name="liveFrom">The month views begin to be counted from the reports in.</param>
    /// <param name="words">The words a page has to hold, none for every page; at most <see cref="MostWords"/>.</param>
    /// <param name="limit">How many pages to return, at most <see cref="MostPages"/>.</param>
    /// <param name="offset">
    /// How many of the most viewed pages to pass over first. One at or past <see cref="MostListed"/> asks for a
    /// slice with nothing in it.
    /// </param>
    /// <exception cref="ArgumentNullException">No month was given.</exception>
    /// <exception cref="ArgumentException">The words are missing, or one of them is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The month begins after the moment of reading, there are more words than <see cref="MostWords"/>, the
    /// limit is outside its bounds, or the offset is negative.
    /// </exception>
    public AllPagesQuery(
        DateTimeOffset asOf,
        RecordedMonth liveFrom,
        ImmutableArray<string> words,
        int limit,
        int offset)
        : base(new TimeRange(DateTimeOffset.UnixEpoch, asOf))
    {
        ArgumentNullException.ThrowIfNull(liveFrom);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(liveFrom.Begins, asOf);

        if (words.IsDefault || words.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("Search for words, or for nothing at all.", nameof(words));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(words.Length, MostWords);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostPages);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        LiveFrom = liveFrom.Begins;
        KeptBefore = liveFrom.Month;
        Words = words;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>The first instant counted from the reports: where the month views are counted from them in begins.</summary>
    public DateTimeOffset LiveFrom { get; }

    /// <summary>The first of the first month whose kept pages are not read.</summary>
    public DateOnly KeptBefore { get; }

    /// <summary>The words a page has to hold.</summary>
    public ImmutableArray<string> Words { get; }

    /// <summary>How many pages to return.</summary>
    public int Limit { get; }

    /// <summary>How many of the most viewed pages to pass over first.</summary>
    public int Offset { get; }

    /// <summary>Who the pages were delivered to.</summary>
    public Population Population { get; init; } = Population.Everybody;
}
