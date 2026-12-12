# 0088 — A crawler is counted as a crawler where visitors came from

- **Status**: accepted
- **Date**: 2026-12-12
- **Applies to**: both editions. **Where visitors came from** gains a **Crawlers** row, and each
  row of `GET /api/sites/{siteId}/sources` a `crawlers` flag. Nothing collected, stored, kept or
  judged changes: the row is read from verdicts already stored, under the ruleset already in force.

## Context

The card counts every visitor by how they arrived, and since ADR 0014 the visitors who named
nowhere are a row of their own, "Came straight here". A crawler names nowhere either. Search
engines' and AI companies' crawlers therefore sat inside that row, and on a website whose server
reports its traffic, where crawlers are a large part of it, the row the owner read as people typing
the address in was mostly machinery. The few crawlers that do send a referrer were worse: what they
named is whatever the crawler chose to write, and it was counted as a site that sent visitors.

The verdicts already say which visitors were crawlers. Asked about people, the card reads only
visits judged `LikelyHuman` and none of this arises. Asked about everybody, it read no verdicts at
all.

## Decision

**Asked about everybody, a crawler is a row of its own, in every grouping.** `JudgedCrawlers`
adds one `crawled` statement to the source list's query, and a visitor it holds is counted on the
row whose `crawlers` flag is set, its source, site and address set aside. The row has an empty
name, like the row of visitors who named nowhere, so the flag is what tells the two apart; it holds
no addresses, so it never opens and no list of a site's addresses holds it. The dashboard calls it
**Crawlers** and draws it in the grey of "Came straight here" at half strength: nothing sent either
of them, and they are still two parts of the whole.

**"Crawler" means the four verdicts that say so.** `KnownSearchCrawler`, `KnownAiCrawler`,
`SuspectedAiCrawler` and `GenericWebCrawler`, bound as a parameter by their stored names. Uptime
checks, scrapers, scanners and browser automation keep being counted by how they arrived: none of
them is a crawler, and the **Who's visiting** card is where machinery is told from people.

**A visitor is a crawler only where every judged visit was a crawler's.** Each visit is reduced to
its newest verdict by the same `argMax` over `(ruleset_major, ruleset_minor, classified_at)` the
rest of the engine uses, read from one longest visit before the window so that a visit begun before
it and ending inside it is judged; a visitor with any judged visit of another kind is counted by how
they arrived. A visit not yet judged decides nothing, so a period's newest minutes count their
crawlers by arrival until the verdicts land, exactly as the people-only question leaves them out
until then.

**Asked about people, nothing is picked out.** No crawler is among them, the statement is not
added, and every row's flag is false.

**The note under the card ignores crawlers.** "Most visitors came straight here" explains people
arriving by ways that carry no link, so it reads the row of visitors who named nowhere alone.

## Consequences

- No capture surface changes. The row is drawn from verdicts at query time, so the tracker, the
  image fallback, the server collector and every integration send exactly what they sent; a website
  sees as many crawlers on the card as its reporting shows the engine.
- The question about everybody now reads `session_classifications` once, over the same range and
  with the same reduction the people-only question has always read, so it costs no more than that.
- `AnalyticsSqlCompilerTests` holds the statement, the four categories and the people-only
  question's absence of it; `TrafficReadTests.A_Member_Sees_Crawlers_Apart_From_Visitors_Who_Came_Straight_In`
  proves a search crawler, a confirmed and a claimed AI crawler on one row, a crawler's referrer
  never listed as a site, and people kept by how they arrived; `site-sources.test.tsx` the card.
