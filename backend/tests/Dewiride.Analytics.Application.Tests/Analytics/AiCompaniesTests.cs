using Dewiride.Analytics.Application.Analytics;

namespace Dewiride.Analytics.Application.Tests.Analytics;

/// <summary>
/// Covers gathering a window's AI crawler visits into the companies that confirmed them.
/// </summary>
public sealed class AiCompaniesTests
{
    [Fact]
    public void A_Company_Is_Counted_Across_Every_Crawler_It_Confirmed()
    {
        var gathered = AiCompanies.Of(
        [
            Confirmed("OpenAI", "GPTBot", "ai-training", 7, 9),
            Confirmed("OpenAI", "OAI-SearchBot", "ai-search", 3, 4),
        ]);

        gathered.Confirmed.Should().ContainSingle();
        gathered.Confirmed[0].Name.Should().Be("OpenAI");
        gathered.Confirmed[0].Visits.Should().Be(10);
        gathered.Confirmed[0].PageViews.Should().Be(13);
        gathered.Confirmed[0].Crawlers.Select(crawler => crawler.Crawler).Should().Equal("GPTBot", "OAI-SearchBot");
    }

    /// <summary>
    /// The busiest company first, and the name breaking a tie, so the same window always lists the
    /// companies in the same order wherever it is shown.
    /// </summary>
    [Fact]
    public void Companies_Are_Listed_Busiest_First_With_The_Name_Breaking_A_Tie()
    {
        var gathered = AiCompanies.Of(
        [
            Confirmed("Perplexity", "PerplexityBot", "ai-search", 2, 2),
            Confirmed("OpenAI", "GPTBot", "ai-training", 5, 5),
            Confirmed("Anthropic", "ClaudeBot", "ai-training", 2, 3),
        ]);

        gathered.Confirmed.Select(company => company.Name).Should().Equal("OpenAI", "Anthropic", "Perplexity");
    }

    /// <summary>
    /// A name anybody can write is never a company's: visits nothing confirmed are counted under the
    /// name they gave and attributed to nobody.
    /// </summary>
    [Fact]
    public void Visits_Nothing_Confirmed_Are_Kept_Apart_And_Named_Under_No_Company()
    {
        var gathered = AiCompanies.Of(
        [
            Confirmed("OpenAI", "GPTBot", "ai-training", 4, 4),
            new AiCrawlerVisitsRow(false, string.Empty, "GPTBot", "ai-training", 6, 8),
            new AiCrawlerVisitsRow(false, string.Empty, "ClaudeBot", "ai-training", 1, 1),
        ]);

        gathered.Confirmed.Select(company => company.Name).Should().Equal("OpenAI");
        gathered.Confirmed[0].Visits.Should().Be(4);
        gathered.Unconfirmed.Visits.Should().Be(7);
        gathered.Unconfirmed.PageViews.Should().Be(9);
        gathered.Unconfirmed.Names.Select(name => name.Crawler).Should().Equal("GPTBot", "ClaudeBot");
    }

    [Fact]
    public void A_Window_No_AI_Crawler_Visited_Gathers_Into_Nothing()
    {
        var gathered = AiCompanies.Of([]);

        gathered.Confirmed.Should().BeEmpty();
        gathered.Unconfirmed.Visits.Should().Be(0);
        gathered.Unconfirmed.Names.Should().BeEmpty();
    }

    private static AiCrawlerVisitsRow Confirmed(
        string company,
        string crawler,
        string purpose,
        long visits,
        long pageViews) =>
        new(true, company, crawler, purpose, visits, pageViews);
}
