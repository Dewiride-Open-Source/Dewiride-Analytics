# 0089 — A crawler is named wherever it is counted

- **Status**: accepted
- **Date**: 2026-12-12
- **Applies to**: both editions. The **Crawlers** row of **Where your visitors come from** opens to
  who the crawlers were, behind a new `GET /api/sites/{siteId}/sources/crawlers`, and **Live** and
  the **User journey** name a crawler nothing confirmed as well as a confirmed one. Replaces the rule
  in ADR 0087 that a row names a crawler only once it is confirmed. Nothing collected, stored, kept or
  judged changes: every name is read from verdicts already stored, under the ruleset already in force.

## Context

ADR 0088 made crawlers a row of their own on the sources card, and the first question asked of it
was which crawlers they were. The row answered with a count. On the website it was measured on, a
week held four thousand crawler visitors, and the largest share of them — `meta-webindexer`, two
thousand — was nowhere on the screen by name, because nothing confirms Meta's crawlers.

Live and the visit list had the same gap. ADR 0087 named a crawler on a row only beside a
confirmation, so a visit judged `SuspectedAiCrawler` showed the category and nothing else, though
the verdict carries the name the crawler gave. That name is not text the visitor wrote: it is the
token of the catalogue entry the user agent matched, spelt by this product, so it can be shown as
safely as any other catalogue value. What it cannot be is evidence of who sent the visit, and the
company the catalogue files it under is exactly the inference rule 12 forbids presenting.

## Decision

**The row of crawlers opens to who they were, grouped by the verdict.** `JudgedCrawlers.Named()`
picks out the same visitors as `JudgedCrawlers.Among(Population.Everybody)` — every judged visit in
the window a crawler's — and carries, from each visitor's newest judged visit, the category, the
token of `identity.declared_crawler` and the `operator` of `identity.confirmed_crawler`.
`CompileSiteSourceCrawlers` joins it to the very `sourced` selection the source list counts (the
two statements share `SourcedVisitors`), so the crawlers listed are exactly the visitors on the row
and add up to it. The answer is unpaged: the names are the catalogue's, and few.

The dashboard groups the list in one order whatever the sizes — **Search engine crawlers**, **AI
crawlers**, **Say they're AI crawlers**, **Other crawlers** — so a crawler that only claims an AI
company's name sits beside the confirmed AI crawlers and apart from them, as rule 12 requires
everywhere. Each share is of the crawlers' own visitors, as a site's addresses are of the site's.
The row opens in both views; on the overall view a part of the ring list can now open as a ranked
row does, and the ring stays level with the parts it draws while one is open.

**A crawler is named by the name it gave, and by its company only once confirmed.** One rule, on
the card, on Live and on the visit list:

- confirmed, with a name: `Googlebot · Google`;
- confirmed, with no catalogue name: the company alone, `Google`;
- a catalogue name nothing confirmed: `meta-webindexer · not confirmed`, the qualifier quieter than
  the name, and no company, ever;
- no catalogue name and nothing confirmed: on the card, **Names not on our list**; on a row,
  nothing beyond the category.

The company is read from the confirmation alone. `identity.declared_crawler` carries the
catalogue's operator too, and neither the statement nor the dashboard reads it. The types say so:
`ClaimedCrawlerName` has no company to fill in.

## Consequences

- No capture surface changes. Names are read from verdicts at query time, so the tracker, the image
  fallback, the server collector and every integration send exactly what they sent.
- A name the catalogue does not hold stays unnamed. The user agent it arrived with is never stored
  as a name or shown, so a crawler that is new to the catalogue reads as **Names not on our list**
  until an entry is added for it.
- The newest visit decides a visitor's name. A visitor key whose visits gave different names in one
  period — rare, since a crawler keeps its user agent — is listed under the newest.
- `AnalyticsSqlCompilerTests.Site_Source_Crawlers` holds the statement, with tests that it counts
  the source list's own visitors and reads a company from a confirmation alone;
  `TrafficReadTests.A_Member_Sees_Crawlers_Apart_From_Visitors_Who_Came_Straight_In` proves a
  confirmed search crawler and AI crawler named with their companies and a claimed one with none;
  `verdicts.test.ts`, `site-sources.test.tsx`, `site-live.test.tsx` and `journeys.test.tsx` the
  naming on every screen.
