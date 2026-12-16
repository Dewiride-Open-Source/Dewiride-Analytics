# 0092 — A campaign is an advert somebody paid for

- **Status**: accepted
- **Date**: 2026-12-16
- **Applies to**: both editions share the rule, because it is part of how the campaign question is
  compiled; only the hosted service reads tags into the store and shows the report. Changes one
  condition in `AnalyticsSqlCompiler.CampaignCounts` and renames the visits beside the list from
  `untagged` to `unattributed` in the answer and on the wire. No migration, no new column, nothing
  new collected and no retention changed: the tags kept under 0085 are read exactly as before, and
  every stored page view is judged by the new rule the moment it is released. Nothing in
  `integrations/` or in the tracker changes.
- **Revises**: [0085](0085-a-visit-is-counted-under-the-first-campaign-it-named.md), whose campaign
  was any tag at all.

## Context

The campaign report exists for somebody paying for advertising, to see what each advert brought and
how many of those visits were people. Under 0085 a visit's campaign was the first page view in it
carrying any of the three names or a click identifier, so the report listed whatever anybody had
tagged a link with. Websites that run no advertising showed campaigns: `chatgpt.com`, because the
assistant appends `utm_source=chatgpt.com` to the links it hands out; a newsletter, because its
sending service tags every link `utm_medium=email`; and on the hosted service's own website a test
link of ours, `utm_medium=test`. The owner's reading of the card was the right one: a campaign is
something paid for.

Measured on the hosted service, the page views carrying a tag in the 30 days to 16 December 2026:

| What the tags said                                                   | Page views | Websites |
| -------------------------------------------------------------------- | ---------: | -------: |
| A Google advert (click identifier, with or without `utm_medium=cpc`) |         11 |        2 |
| `utm_source=chatgpt.com`, nothing else                               |          9 |        2 |
| A newsletter, `utm_medium=email`                                     |          2 |        1 |
| `utm_source=perplexity`, nothing else                                |          1 |        1 |
| Our own test link, `utm_medium=test`                                 |          1 |        1 |

More than half of what the report listed was not advertising, and three of the five websites listed
nothing else.

## Decision

**A page view names a campaign when it names an advert somebody paid for**, by the rule Google
Analytics sorts its paid channels with ("[GA4] Default channel group", read 2026-12-16), because it
is the convention advertisers tag their links for and the one their other tools already apply:

- **an advertising network's click identifier** — `gclid`, `gbraid`, `wbraid` or `msclkid`, which
  0085 already reduces to the network's name — marks a paid click on its own, whatever the tags say;
- **a paid medium**: one matching `^(.*cp.*|ppc|retargeting|paid.*)$` — the medium of that tool's
  Paid Search, Paid Social, Paid Shopping, Paid Video and Paid Other channels, which takes `cpc`,
  `cpm`, `cpv`, `ppc`, `paid_social` and `paid-search` — or one of `display`, `banner`, `expandable`
  and `interstitial`, its Display channel (its fifth, `cpm`, is already in the pattern);
- **a campaign named `cross-network`**, that tool's channel for Google campaigns run across every
  placement at once.

Every comparison ignores case — "Channel definitions aren't case sensitive" — so `CPC` is `cpc`.
The source decides nothing: the paid channels that read one need a paid medium as well, and a source
alone is somewhere a visitor came from, which the list of where visitors came from already counts.

**A visit's campaign is the first advert any of its page views named**, by when each was received
and then by its identifier, as before. A visit that opened a newsletter's link and then an advert's
counts under the advert; one that named no advert is counted beside the list with every other visit,
however its links were tagged.

**The visits beside the list are the ones no advert brought**, and the answer calls them that:
`SiteCampaigns.Unattributed`, `unattributed` in `GET /api/sites/{siteId}/campaigns`, and
`unattributed` in the statement. "Untagged" stopped being true of them the moment a tagged newsletter
joined them. The hosted service's card is titled **Ad campaigns** and closes its list with **All other
visits**: not "visits not from an ad", which an advert whose link carried neither a paid medium nor a
network's identifier would make untrue.

The pattern and the list are constants of the compiler — static text, never a value from a request.

## Consequences

- The rule is applied when the question is asked, to what 0085 stored, so the whole history of the
  report is read by it from the day it is released; nothing is rewritten.
- An advert tagged outside the convention — `utm_medium=facebook_ads`, or a paid post tagged
  `utm_medium=social` — is not listed, and its visits are among all the others. The card says how
  to tag an advert where it has nothing to list, and the hosted service's page about the report says
  which mediums count.
- The open-source edition reads no tags, so its answer is unchanged: no campaigns, and every judged
  visit beside the list.
- The admin application's campaign figures, which attribute the hosted service's own sign-ups, are a
  different question with their own reading of tags and are not changed by this.
