# 0087 — An AI company is named only where it confirmed the visit

- **Status**: accepted
- **Date**: 2026-12-12
- **Applies to**: both editions. The overview gains an **AI companies** card, the engine a
  `GET /api/sites/{siteId}/traffic/ai-crawlers` answer behind it, and **Live** and the **User
  journey** name a confirmed crawler together with its company. Nothing collected, stored, kept or
  judged changes: every figure is read from verdicts already stored, under the ruleset already in
  force.

## Context

Which AI companies read a website is the question most often asked of this product by the people
it is for, and the verdicts already hold the answer. A visit is a `KnownAiCrawler` only once the
address it came from is one its company publishes as its crawlers', or answers to a name in that
company's domain; the `identity.confirmed_crawler` reason carries the company, and the
`identity.declared_crawler` reason beside it the crawler's name and purpose — both written by the
classifier from its own catalogue, never text the visitor wrote. A visit that gave an AI crawler's
name and was confirmed by nothing is a `SuspectedAiCrawler`, and carries the declared reason alone.

The overview said none of this. The breakdown counted both kinds, and the picture of who came drew
them inside machinery. Live and the visit list named a confirmed crawler by its token alone, so a
reader had to know whose GPTBot it was.

## Decision

**A company is named beside the visits it confirmed, and nowhere else.** The answer has two
fields, never one list with a flag: `companies`, each with its visits, its pages and its crawlers
busiest first; and `unconfirmed`, the names used by visits nothing confirmed, with no company at
all. The card keeps them as two lists under **Confirmed** and **Not confirmed**, the second with one
sentence saying that nothing confirmed the names. A name a visitor can claim is never lifted onto a
company, however it was spelt.

**The statement is the breakdown's, narrowed.** `AiCrawlerVisitsQuery` takes one verdict per visit
by the same `argMax` over `(ruleset_major, ruleset_minor, classified_at)`, reads company, crawler
and purpose from that one verdict's reasons, and keeps the two AI categories, so its visits add up
to the breakdown's own counts for them. The purpose is read from the confirmation where there is
one — the purpose the verdict was decided on, and a confirmed crawler need not have given a name —
and from the name's reason otherwise. Codes and categories are bound values; nothing is
interpolated.

**The card stands after Who's visiting, as the closer look at part of it.** Above its lists, the
same visits over the period, confirmed and claimed stacked apart in the accent and the accent at
half strength, cut as the overview's picture is cut — by the month over all time's twelve months —
with the figures as a table. It reads the series the picture of who came reads, so a screen drawing
that already holds it. A company that sent one crawler names it beneath; one that sent several
opens to them, each a share of the company's visits. A period no AI crawler visited says so and
offers **Report from your server**, since crawlers seldom run the tracking code. A screen kept to
people leaves the card out: no AI crawler is among them.

**A confirmed crawler is named with its company everywhere a visit is listed.** `namedAs` returns
the crawler and the company, and Live and the visit list write them as one catalogue sentence,
"GPTBot · OpenAI", either alone where the other is missing. The declared token is lifted only beside
a confirmation from the same company; a name the address contradicts is a false claim and is never
confirmed.

## Consequences

- No capture surface changes. The card is read from verdicts at query time, so the tracker, the
  image fallback, the server collector and every integration send exactly what they sent; a website
  sees AI crawlers on the card to the extent its server reports them, which the empty state says.
- Companies that publish no way of confirming their crawlers — Meta and Amazon among them — appear
  only under **Not confirmed**, by the names their crawlers give. That is the whole truth about
  them, and the card does not improve on it.
- `TrafficReadTests.A_Member_Sees_Which_AI_Companies_Read_Their_Site` proves the grouping end to
  end, a nameless confirmed crawler included, and both refusal theories now ask the new address;
  `AnalyticsSqlCompilerTests.Ai_Crawler_Visits` holds the statement; `site-ai-crawlers.test.tsx`
  the card.
