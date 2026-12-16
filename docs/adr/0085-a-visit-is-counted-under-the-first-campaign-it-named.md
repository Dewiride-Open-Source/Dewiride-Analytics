# 0085 — A visit is counted under the first campaign it named

- **Status**: accepted
- **Date**: 2026-12-12
- **Applies to**: both editions share what is stored and how it is asked for; only the hosted service
  reads a campaign into it and shows the report. Adds four columns to `events` (ClickHouse
  `0018_the_campaign_a_page_was_opened_from.sql`), a reading seam at ingest, a question in the
  analytics vocabulary, `GET /api/sites/{siteId}/campaigns`, and a place on a website's overview for
  a card an edition adds. Collects three names from a page's address that were dropped before, and
  widens no retention envelope: they are kept exactly as long as the page view they arrived with.
  Nothing in `integrations/` or in the tracker changes — see "Where the tags come from".
- **Follows**: [0084](0084-google-s-own-search-pages-are-google-search.md), whose rule that a visitor
  belongs to the first site that sent them is the one a campaign follows here.
- **Revised by**: [0092](0092-a-campaign-is-an-advert-somebody-paid-for.md), which counts a page
  view under a campaign only where it names an advert somebody paid for.

## Context

A website's owner who pays for advertising wants to know what each advert brought, and this product
can answer the question no advertising network answers about itself: how many of those visits were
people. Until now it could not answer either half. The query of the address a page was opened at is
not kept unless a site is set to keep query strings, which none is by default — it can carry what
somebody searched for, or their address — and the query is where a campaign names itself:
`utm_source`, `utm_medium` and `utm_campaign` by the convention every analytics tool reads, and an
advertising network's own click identifier where the network appends one. The source list names the
site a visitor was sent from, which for an advert on a search page is the search engine: a paid
click and an unpaid one read alike.

The owner decided that the campaign report belongs to the hosted service (owner decision D3). The
schema stays one, as it must for both editions to run the same tables.

## Decision

**Three names and a network are read from a page view's address as it arrives, and nothing else is
kept from the query.** `Campaign` carries the source, the medium and the campaign's name, and the
network whose click it was. `ICampaignTags` reads them, for page views alone — every other report is
an account of a page already arrived at — and the query is dropped afterwards as before.

- The keyword and the version of an advert (`utm_term`, `utm_content`) are not kept: the report does
  not count by them, and a keyword can be what somebody typed into a search box.
- A network is established by its click identifier being present, and the identifier's value is
  never read: `gclid`, `gbraid` and `wbraid` are Google's, `msclkid` Microsoft's. Only networks whose
  identifier marks an advert's click alone are read. `fbclid` is not, because Meta appends it to
  ordinary links shared in its apps as well, so its presence does not mean somebody paid for the
  visit. An advert on Meta is counted by the tags its link carries, like any other link.
- A name holding an at sign is not kept, because a link with an address in it is carrying a person
  rather than a campaign. Names are kept as written, so `Spring` and `spring` are two campaigns, as
  in the tools that set the convention.

**The open-source edition reads none.** `NoCampaignTags` is its answer: every page view it stores
names no campaign, and the four columns are there and empty, which costs next to nothing on disk.
The hosted service registers the reader that fills them, and bounds what it keeps of each name.

**A visit's campaign is the first one any of its page views named**, ordered by when the report was
received and then by its identifier, as 0084 settles a visitor's source. Not the page view that
opened the visit: where a site's own server and the visitor's browser both report a page view, the
server's copy can open the visit without the query that the browser's copy carries, and the campaign
would be lost to whichever arrived first. A visit none of whose page views named one is untagged.

**The report counts judged visits, each under its newest verdict.** A visit is counted once, in the
category the newest ruleset that judged it gave it, as the list of judged visits reads a verdict; a
visit no ruleset has judged yet is counted nowhere until one has. The answer
lists, for each campaign, its visits by category, and the dashboard folds the categories into the
same four tones it draws everywhere else. Visits that named no campaign are counted beside the list
rather than in it, so a period's tagged visits can be read against everything else it received. At
most the fifty busiest campaigns are listed, ordered by their visits and then by their names, so two
campaigns with as many visits keep their places between one asking and the next.

**The question is asked through a public endpoint that answers from what is stored.**
`GET /api/sites/{siteId}/campaigns?from&to` is shut behind a sign-in and a membership of the site's
organisation like every other read of a site, and takes its window on the same terms as the site's
other reads. In the open-source edition it answers truthfully: no campaigns, and every judged visit
untagged. Putting it beside the other reads rather than in the commercial edition keeps one
statement of how a window is refused and how a site is scoped, which a second copy would let drift.

**An edition can add a card to a website's overview.** `overviewPanels` on the dashboard's edition
contract lists them, and the overview places them directly under where its visitors came from,
because a campaign answers the same question more exactly. The open-source edition adds none.

### Where the tags come from

A campaign is read from the address a report names, so each capture surface carries one exactly when
it names the address whole:

| Surface                                                       | Carries a campaign                                                                                                                            |
| ------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------- |
| The tracker in the visitor's browser                          | Yes — the address as the visitor opened it.                                                                                                   |
| The no-script image of the snippet a site's owner pastes      | Yes — its page is the address the browser says the image was requested from, which the snippet's referrer policy lets the browser send whole. |
| A site's own server reporting to `/collect/server`            | When it sends `url` whole.                                                                                                                    |
| The WordPress plugin's server reports and its no-script image | No — both name the page without its query, deliberately, because a query can hold what a reader searched for.                                 |

A visitor on a WordPress site whose browser runs the plugin's tracker is counted under their
campaign all the same, because the tracker's copy of the page view carries it and the first tagged
copy wins. Only a visit nothing but the plugin's server and image saw is untagged.

## Consequences

- The report begins on the day this is released. A visit from before then named no campaign that
  was kept, and is untagged.
- A click on an advert placed on Google's search pages is listed under Google search in the source
  list and under its campaign here. The two answer different questions — where the visitor was sent
  from, and which link they followed — and neither is wrong.
- An advert whose link carries no tags and whose network appends no identifier that is read is
  untagged. Tagging a link is the advertiser's to do, and the hosted service's report says so where
  it is empty.
- The names are whatever the link says. A misspelt campaign is a second campaign, and is shown as
  one.
