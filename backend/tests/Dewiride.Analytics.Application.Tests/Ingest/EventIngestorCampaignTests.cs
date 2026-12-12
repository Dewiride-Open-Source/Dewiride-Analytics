using Dewiride.Analytics.Application.Ingest;
using Dewiride.Analytics.Domain.Telemetry;

namespace Dewiride.Analytics.Application.Tests.Ingest;

/// <summary>
/// Covers which reports have a campaign read from their address, and what is kept of it.
/// </summary>
public sealed class EventIngestorCampaignTests
{
    private const string TaggedAddress =
        "https://example.com/pricing?utm_source=google&utm_medium=cpc&utm_campaign=spring&gclid=abc";

    private static readonly Campaign Spring = new()
    {
        Source = "google",
        Medium = "cpc",
        Name = "spring",
        Network = AdNetwork.Google,
    };

    [Fact]
    public async Task A_page_view_keeps_the_campaign_its_address_named()
    {
        var harness = IngestHarness.ForSite().Naming(Spring);

        await harness.IngestAsync(IngestHarness.PageView(TaggedAddress));

        harness.Single.Campaign.Should().Be(Spring);
        harness.CampaignsReadFrom.Should().ContainSingle().Which.Should().Be(new Uri(TaggedAddress));
    }

    [Fact]
    public async Task A_page_view_whose_address_names_no_campaign_keeps_none()
    {
        var harness = IngestHarness.ForSite();

        await harness.IngestAsync(IngestHarness.PageView(TaggedAddress));

        harness.Single.Campaign.Should().BeNull();
    }

    [Theory]
    [InlineData(EventKind.Engagement)]
    [InlineData(EventKind.Exit)]
    [InlineData(EventKind.Action)]
    public async Task A_report_about_a_page_already_open_has_no_campaign_read_from_it(EventKind kind)
    {
        var harness = IngestHarness.ForSite().Naming(Spring);

        await harness.IngestAsync(IngestHarness.PageView(TaggedAddress, kind));

        harness.Single.Campaign.Should().BeNull();
        harness.CampaignsReadFrom.Should().BeEmpty();
    }

    [Fact]
    public async Task A_campaign_is_kept_whether_or_not_the_site_keeps_the_query_it_was_read_from()
    {
        var harness = IngestHarness.ForSite(retainQueryStrings: false).Naming(Spring);

        await harness.IngestAsync(IngestHarness.PageView(TaggedAddress));

        harness.Single.QueryString.Should().BeNull();
        harness.Single.Campaign.Should().Be(Spring);
    }

    [Fact]
    public async Task A_page_view_that_is_turned_away_has_no_campaign_read_from_it()
    {
        var harness = IngestHarness.ForSite(measuring: false).Naming(Spring);

        var outcome = await harness.IngestAsync(IngestHarness.PageView(TaggedAddress));

        outcome.Should().Be(IngestOutcome.Rejected);
        harness.Stored.Should().BeEmpty();
        harness.CampaignsReadFrom.Should().BeEmpty();
    }
}
