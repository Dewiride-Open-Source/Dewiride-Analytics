namespace Dewiride.Analytics.Application.Analytics;

/// <summary>
/// A window's AI crawler visits, gathered into the companies that confirmed them and the names
/// nothing did.
/// </summary>
/// <remarks>
/// <para>
/// Written once because two things tell somebody which AI companies read their website — the card
/// on the overview and the summary sent at the end of a week — and a second copy of the grouping
/// would be a second answer to the same question, free to name a company the other leaves out.
/// </para>
/// <para>
/// A company is named only where it confirmed the visits as its own crawler's. A visit that merely
/// gave a crawler's name is counted under the name it gave and attributed to nobody, because the
/// name is written by whoever sent the visit.
/// </para>
/// </remarks>
/// <param name="Confirmed">The companies that confirmed visits as their crawlers', busiest first.</param>
/// <param name="Unconfirmed">The visits that gave an AI crawler's name and that nothing confirmed.</param>
public sealed record AiCompanies(IReadOnlyList<AiCompany> Confirmed, AiCrawlerClaim Unconfirmed)
{
    /// <summary>
    /// Gathers a window's rows.
    /// </summary>
    /// <remarks>
    /// A company's place is its own total, the busiest first and the name breaking a tie, so the
    /// same window always lists the companies in the same order. The crawlers under it, and the
    /// names beneath, keep the order the statement gave them, which is already busiest first.
    /// </remarks>
    /// <param name="rows">The visits, one row per company, crawler name and purpose.</param>
    /// <returns>The companies and the unconfirmed names.</returns>
    public static AiCompanies Of(IReadOnlyList<AiCrawlerVisitsRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var companies = rows
            .Where(row => row.Confirmed)
            .GroupBy(row => row.Operator, StringComparer.Ordinal)
            .Select(company => new AiCompany(
                company.Key,
                company.Sum(row => row.Sessions),
                company.Sum(row => row.PageViews),
                [.. company]))
            .OrderByDescending(company => company.Visits)
            .ThenBy(company => company.Name, StringComparer.Ordinal)
            .ToList();

        var claimed = rows.Where(row => !row.Confirmed).ToList();

        return new AiCompanies(
            companies,
            new AiCrawlerClaim(claimed.Sum(row => row.Sessions), claimed.Sum(row => row.PageViews), claimed));
    }
}

/// <summary>
/// The visits one company confirmed as its crawlers'.
/// </summary>
/// <param name="Name">The company.</param>
/// <param name="Visits">How many visits.</param>
/// <param name="PageViews">How many pages those visits asked for.</param>
/// <param name="Crawlers">Its crawlers that came, busiest first.</param>
public sealed record AiCompany(string Name, long Visits, long PageViews, IReadOnlyList<AiCrawlerVisitsRow> Crawlers);

/// <summary>
/// The visits that used an AI crawler's name without anything confirming it.
/// </summary>
/// <param name="Visits">How many visits.</param>
/// <param name="PageViews">How many pages those visits asked for.</param>
/// <param name="Names">The names they gave, busiest first.</param>
public sealed record AiCrawlerClaim(long Visits, long PageViews, IReadOnlyList<AiCrawlerVisitsRow> Names);
