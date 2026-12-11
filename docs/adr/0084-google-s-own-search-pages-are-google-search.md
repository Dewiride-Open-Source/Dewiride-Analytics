# 0084 — Google's own search pages are Google search, and a source opens to its addresses

- **Status**: accepted
- **Date**: 2026-12-11
- **Applies to**: both editions, and the whole of it is in the free product. Changes how a sending
  address is named when a question is asked, the source list's groupings and its rows, and moves the
  ruleset to 13.1; adds no column and no migration, collects nothing new and widens no retention
  envelope. Nothing in `integrations/` or in the tracker changes, because the referrer every surface
  already captures is what is named, and nothing in `ee/` reads a source list.
- **Revises**: [0014](0014-where-traffic-comes-from.md), whose reduction to the label in front of the
  public suffix named every address under `google.<suffix>` as Google search, and whose second way of
  reading the list — by the page the link was on — is replaced by opening a site.
- **Follows**: [0056](0056-somebody-can-be-reading-from-a-rented-computer.md), under which the kind of
  a sending site is part of the evidence a verdict keeps, so a change to the catalogue ships with new
  rules rather than on its own.

## Context

On 2026-12-11 the owner reported a morning of traffic from Google Classroom that the dashboard showed
only as "Google", under search engines, and a "Pages" view that repeated the sites with a "/" added.
Both were what 0014 built. It reduced every address to the label in front of its public suffix, so
`classroom.google.com`, `docs.google.com` and `google.co.in` all became `google`, catalogued as Google,
a search engine. 0014 foresaw it: a site whose subdomains do different jobs needs an entry per address,
"and another such address will eventually be found the hard way". `mail.google.com`, `news.google.com`
and `translate.google.com` had entries; Classroom did not.

Read-only queries against production the same day:

- devblogs.dewiride.com received 51 page views from `https://classroom.google.com/` between 07:36
  and 09:22 IST on 2026-12-10, from three visitor keys, and 95 over 8–10 December. A teacher had put
  an article in front of a class: a link, and the opposite of a search.
- Over 120 days four other Google addresses that are not search pages sent 8 page views between
  them, and the Google app on Android, which reports itself as
  `android-app://com.google.android.googlequicksearchbox/`, sent 37 — listed under its package name,
  because no entry knew it.
- Over the last 30 days 20,023 of the 20,088 page views that named a sending address named no path
  beyond `/`. Search engines, social networks and most apps send their bare address, so "Pages" was
  the list of sites again, each with a `/`.

## Decision

**Only Google's own search pages are Google search** (owner decision D10). A catalogue entry now says
how far its name reaches. Most reach every address under their name, as before: `bing` names
`bing.com`, `cn.bing.com` and `bing.co.uk`. `google` reaches only its bare address — `google.com`,
`google.co.in`, `www.google.de`, since a leading `www.` was already cut — because Google runs many
services under its name and only its search pages are search. Any other address under `google.<suffix>`
that the catalogue does not name stands for itself and is a link: `docs.google.com` is listed as
`docs.google.com`, under links from other sites. Two entries are new: `classroom.google.com` as "Google
Classroom", a link, and `com.google.android.googlequicksearchbox` as Google, search, beside the Gmail
app's entry that was already there. Whole-address entries are still checked first, so every entry made
before keeps its name and kind.

The reach is bound into the statement as a fourth array beside the catalogue's three, and the
reduction that makes the lookup safe is unchanged: `google.attacker.test` reduces to `attacker`, which
names nothing, before any reach is consulted.

**This is ruleset 13.1.** The kind of a sending site travels with a verdict as a parameter of the
arrival reason (0056), so a visit from Classroom judged under 13.0 says it arrived from a search engine.
No category, strength, weight or threshold moves: only whether anything sent a visitor bears on a
verdict, and a visit that named a sending address still did. The minor version is what changes, and
history is judged again under it all the same, because progress is kept per version, major and minor
alike. The golden fixtures, which carry their evidence already reconstructed, judge exactly as they did
under 13.0.

**The list is read two ways, and a site opens to its addresses** (owner decision D11). "Overall" and
"Sites" remain; "Pages" goes, and `grouping=page` is refused rather than kept beside its replacement.
Every row of a site now says how many addresses its visitors were sent from and, where there was only
one, which: a row named "Google Classroom" shows `classroom.google.com` beneath its name, and a row
whose one address is its name shows nothing more. A row with several opens, and asks only then for
`grouping=address&within=<the site's name>`. An address is the sending host, with `www.` cut, followed by
the path of the sending page where there is one, and the query string dropped as 0014 settled — so the
page a sender shared shows inside the site that shared it. `within` is bound as a value, refused when
empty, blank or longer than the 253 characters a host name can have, and refused beside any other
grouping. Inside an opened site each address's share is of that site's visitors, because how the site's
visitors divide is the question somebody opening it asks, and the site's own share of the period is on
the row above.

**A visitor belongs to the first site that sent them.** 0014 credited a visitor with `anyIf` over their
reports, which picks an arbitrary one and picked the name and the site separately. A list of addresses
has to add up to the row it opened from, so the name, the site and the address are now settled
together, from the earliest arrival that named a sending address, ordered by when it was received and
then by the report's identifier.

## Consequences

- Google's row loses every visitor who came from a Google address other than its search pages, and
  search engines lose them with it; they reappear under links, named. Nothing else moves between kinds.
- After the release the engine judges history again under 13.1. Verdicts keep their category and
  strength; the reason for a Classroom visit says it arrived by a link.
- A Google service that is neither catalogued nor a search page is shown by its own address. That is
  honest and sometimes unfamiliar; an entry gives it a friendlier name and costs a line of code, applied
  to every period already recorded, as 0014 intended.
- The address of a visit from an Android app is the app's package name, because that is what the app
  reported. Such a row is still named by its catalogue entry where there is one.
- A row of a site costs two more aggregates per question, and the addresses of a site are read only
  when somebody opens it.
