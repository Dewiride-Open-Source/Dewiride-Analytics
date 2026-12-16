using Dewiride.Analytics.Application.Analytics;
using Dewiride.Analytics.Application.Tenancy;
using Dewiride.Analytics.Domain.Sites;
using Dewiride.Analytics.Domain.Telemetry;
using Dewiride.Analytics.Integration.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;

namespace Dewiride.Analytics.Integration.Tests.Telemetry;

/// <summary>
/// Proves that the advert a page view was stored with is counted under the visit it began, as what
/// that visit was concluded to be, and that a link nobody paid for is no campaign however it was
/// tagged.
/// </summary>
/// <remarks>
/// <para>
/// Nothing stores a visit's campaign. It is rebuilt from the page views behind each verdict and
/// joined to the verdict on the identity the engine derived, so the property worth proving is the
/// join: a rebuild naming a visit one millisecond differently from the engine matches nothing, and
/// every campaign comes back empty with no error anywhere.
/// </para>
/// <para>
/// Written through the event sink, which is how the collector stores a page view, so the stored
/// spelling of each network is read back by the same tables that wrote it.
/// </para>
/// </remarks>
/// <param name="stack">The running stack.</param>
[Collection(SharedStackDefinition.Name)]
public sealed class CampaignTests(AnalyticsStackFixture stack)
{
    private const string Reader = "3f6a9c2e1b8d4f7a0c5e2b9d6a3f8c1e";

    private const string Another = "7b2d9e4a1c6f3b8e5a0d7c2f9b4e1a6d";

    private static readonly Campaign Spring = new()
    {
        Source = "google",
        Medium = "cpc",
        Name = "spring-sale",
        Network = AdNetwork.Google,
    };

    private static readonly Campaign Retargeting = new()
    {
        Source = "facebook",
        Medium = "paid_social",
        Name = "winter-retargeting",
    };

    private static readonly Campaign Newsletter = new()
    {
        Source = "newsletter",
        Medium = "email",
        Name = "december",
    };

    private DateTimeOffset Yesterday => stack.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddDays(-1);

    [Fact]
    public async Task A_Visit_Is_Counted_Under_The_Campaign_Its_Arrival_Named()
    {
        var site = await SiteAsync();
        var began = Yesterday;

        await DescribedTraffic.WriteAsync(
            stack,
            Visited(site, began, Reader, "/pricing", Spring),
            Visited(site, began.AddMinutes(2), Reader, "/docs"));

        var campaigns = await CampaignsOfJudgedAsync(site);

        var counted = campaigns.Campaigns.Should().ContainSingle().Which;

        counted.Campaign.Should().Be(Spring);
        counted.Verdicts.Sum(verdict => verdict.Visits).Should().Be(1);
        campaigns.Unattributed.Should().BeEmpty();
    }

    [Fact]
    public async Task A_Visit_No_Advert_Brought_Is_Counted_Beside_The_List()
    {
        var site = await SiteAsync();

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing"));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().BeEmpty();
        campaigns.Unattributed.Sum(verdict => verdict.Visits).Should().Be(1);
    }

    /// <summary>
    /// A newsletter, a shared post, a partner's link, the source an assistant appends to the links it
    /// gives, and a test link name a campaign in the words an advert uses, and nobody paid for any of
    /// them: their visits are counted beside the list with everything else.
    /// </summary>
    /// <param name="source">The link's source.</param>
    /// <param name="medium">The link's medium.</param>
    /// <param name="name">The link's campaign.</param>
    [Theory]
    [InlineData("chatgpt.com", null, null)]
    [InlineData("newsletter", "email", "december")]
    [InlineData("bluesky", "social", "field-kit-launch")]
    [InlineData("partner.example", "referral", null)]
    [InlineData(null, "test", "release-check")]
    public async Task A_Link_Nobody_Paid_For_Names_No_Campaign(string? source, string? medium, string? name)
    {
        var site = await SiteAsync();
        var tagged = new Campaign { Source = source, Medium = medium, Name = name };

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing", tagged));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().BeEmpty();
        campaigns.Unattributed.Sum(verdict => verdict.Visits).Should().Be(1);
    }

    /// <summary>
    /// A medium the paid channels of the most widely used analytics tool accept names an advert, in
    /// any case, and is listed under the names the link gave it.
    /// </summary>
    /// <param name="medium">The link's medium.</param>
    [Theory]
    [InlineData("cpc")]
    [InlineData("CPC")]
    [InlineData("ppc")]
    [InlineData("cpm")]
    [InlineData("Paid_Social")]
    [InlineData("paid-search")]
    [InlineData("retargeting")]
    [InlineData("display")]
    [InlineData("banner")]
    public async Task A_Medium_That_Marks_A_Paid_Advert_Names_A_Campaign(string medium)
    {
        var site = await SiteAsync();
        var advert = new Campaign { Source = "facebook", Medium = medium, Name = "winter" };

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing", advert));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().ContainSingle().Which.Campaign.Should().Be(advert);
        campaigns.Unattributed.Should().BeEmpty();
    }

    /// <summary>
    /// A campaign that names itself as running across every placement is an advert whatever its
    /// medium, as it is in the tool whose channels the rule follows.
    /// </summary>
    [Fact]
    public async Task A_Campaign_Running_Across_Every_Placement_Is_An_Advert()
    {
        var site = await SiteAsync();
        var advert = new Campaign { Source = "google", Medium = "pmax", Name = "Winter Cross-Network" };

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing", advert));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().ContainSingle().Which.Campaign.Should().Be(advert);
    }

    /// <summary>
    /// Somebody who arrived from an advert and then followed a tagged link on the site itself
    /// arrived from the advert, and somebody whose first page named nothing is counted under the
    /// first campaign a later page of the same visit named.
    /// </summary>
    [Fact]
    public async Task A_Visit_Is_Counted_Under_The_First_Campaign_Any_Of_Its_Pages_Named()
    {
        var site = await SiteAsync();
        var began = Yesterday;

        await DescribedTraffic.WriteAsync(
            stack,
            Visited(site, began, Reader, "/pricing", Spring),
            Visited(site, began.AddMinutes(1), Reader, "/docs", Retargeting),
            Visited(site, began.AddHours(2), Another, "/"),
            Visited(site, began.AddHours(2).AddMinutes(1), Another, "/blog", Retargeting));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Select(counted => counted.Campaign).Should().BeEquivalentTo([Spring, Retargeting]);
        campaigns.Campaigns.Should().AllSatisfy(counted => counted.Verdicts.Sum(verdict => verdict.Visits).Should().Be(1));
        campaigns.Unattributed.Should().BeEmpty();
    }

    /// <summary>
    /// A visit is counted under the first advert it named rather than the first tag: a newsletter's
    /// link opened before an advert's in the same visit does not stand in for the advert.
    /// </summary>
    [Fact]
    public async Task A_Visit_Is_Counted_Under_The_First_Advert_It_Named_Not_Its_First_Tag()
    {
        var site = await SiteAsync();
        var began = Yesterday;

        await DescribedTraffic.WriteAsync(
            stack,
            Visited(site, began, Reader, "/blog", Newsletter),
            Visited(site, began.AddMinutes(1), Reader, "/pricing", Spring));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().ContainSingle().Which.Campaign.Should().Be(Spring);
        campaigns.Unattributed.Should().BeEmpty();
    }

    /// <summary>
    /// Where a site's own server and the visitor's browser both reported an arrival, the server's copy
    /// stands for it, and the server was told the path alone. The campaign the browser's copy carried
    /// is still the visit's.
    /// </summary>
    [Fact]
    public async Task A_Campaign_The_Browser_Reported_Is_Kept_When_The_Server_Reported_The_Same_Arrival()
    {
        var site = await SiteAsync();
        var began = Yesterday;

        await DescribedTraffic.WriteAsync(
            stack,
            Visited(site, began, Reader, "/pricing") with { Surface = IngestSurface.WordPressPlugin },
            Visited(site, began.AddSeconds(1), Reader, "/pricing", Spring));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().ContainSingle().Which.Campaign.Should().Be(Spring);
        campaigns.Unattributed.Should().BeEmpty();
    }

    /// <summary>
    /// An advert whose link carried none of the names still names the network whose click identifier
    /// it carried, which is how an advert with automatic tagging and nothing else arrives.
    /// </summary>
    [Fact]
    public async Task A_Campaign_Named_By_Its_Network_Alone_Is_A_Campaign()
    {
        var site = await SiteAsync();
        var clicked = new Campaign { Network = AdNetwork.Microsoft };

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing", clicked));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Should().ContainSingle().Which.Campaign.Should().Be(clicked);
    }

    [Fact]
    public async Task Campaigns_Are_Listed_Busiest_First()
    {
        var site = await SiteAsync();
        var began = Yesterday;

        await DescribedTraffic.WriteAsync(
            stack,
            Visited(site, began, Reader, "/pricing", Spring),
            Visited(site, began.AddHours(1), Another, "/", Retargeting),
            Visited(site, began.AddHours(2), "0e9d8c7b6a5f4e3d2c1b0a9f8e7d6c5b", "/blog", Retargeting));

        var campaigns = await CampaignsOfJudgedAsync(site);

        campaigns.Campaigns.Select(counted => counted.Campaign).Should().Equal(Retargeting, Spring);
        campaigns.Campaigns.Select(counted => counted.Verdicts.Sum(verdict => verdict.Visits)).Should().Equal(2, 1);
    }

    /// <summary>
    /// Only judged visits are counted, so a period nothing has been judged in holds no campaigns and
    /// no other visits either.
    /// </summary>
    [Fact]
    public async Task Visits_Nobody_Has_Judged_Are_Counted_Nowhere()
    {
        var site = await SiteAsync();

        await DescribedTraffic.WriteAsync(stack, Visited(site, Yesterday, Reader, "/pricing", Spring));

        var campaigns = await CampaignsOfAsync(site);

        campaigns.Campaigns.Should().BeEmpty();
        campaigns.Unattributed.Should().BeEmpty();
    }

    private Task<Site> SiteAsync() =>
        ControlPlaneSeed.AddSiteAsync(stack, domain: $"{Guid.NewGuid():n}.example.com");

    private async Task<SiteCampaigns> CampaignsOfJudgedAsync(Site site)
    {
        await DescribedTraffic.JudgeAsync(stack, site);

        return await CampaignsOfAsync(site);
    }

    private Task<SiteCampaigns> CampaignsOfAsync(Site site)
    {
        var now = stack.Services.GetRequiredService<TimeProvider>().GetUtcNow();

        return stack.Services.GetRequiredService<ITelemetryQueries>()
            .GetSiteCampaignsAsync(
                new TenantScope(site.Id, site.OrganizationId, SiteRole.Viewer, site.TimeZoneId, site.CreatedAt),
                new SiteCampaignsQuery(new TimeRange(now.AddDays(-2), now.AddMinutes(1)), TimeSpan.FromMinutes(30), SiteCampaignsQuery.MostCampaigns),
                Cancellation.Token);
    }

    private static RawEvent Visited(Site site, DateTimeOffset at, string visitor, string path, Campaign? campaign = null) =>
        DescribedTraffic.Placed(DescribedTraffic.Arrived(site.Id, at, path)) with
        {
            VisitorKey = visitor,
            Campaign = campaign,
        };
}
