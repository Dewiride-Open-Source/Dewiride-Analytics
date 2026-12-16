# 0093 — A person hears about their week once, on Monday

- **Status**: accepted
- **Date**: 2026-12-16
- **Applies to**: the hosted service sends the summary; the open-source edition sends nothing on a
  schedule. What the summary is built on is in both editions and changes nothing a self-hosted
  install does: `ITenantScopeProvider.ResolveForAsync`, the AI-company grouping moved from the API
  into `Application/Analytics`, `EmailMessage.Headers`, the mail design system's section, figure,
  bar, ranking, fact and stop blocks, and the dashboard edition contract's `personalCards` and
  `emailStop` with the `/app/emails/stop` screen, which the open-source edition answers by sending
  somebody to sign in. One table, `billing.weekly_summaries`, one row per person. Nothing new is
  collected about visitors and no retention changes; the hosted service's privacy policy names the
  summary among the purposes it uses a customer's address for. Nothing in `integrations/` or in
  the tracker changes.

## Context

The hosted service's customers asked for one email a week that says how their websites did,
beside the week before, with real figures in it. Four things shape it.

- **The figures are the product.** A summary is read and then, sometimes, checked against the
  dashboard. A number that disagrees with the screen its link opens is a measurement product
  failing at the one thing it sells, so the summary may only say what the dashboard says about the
  same days, in the dashboard's words.
- **Mail is a shared, small allowance.** The hosted service sends through its mail service onto
  Azure Communication Services, whose default allowance on a custom domain is 30 messages a minute
  and 100 an hour per subscription ("Service limits for Azure Communication Services", Email,
  read 2026-12-16). Confirmation links, password resets, invitations and trial messages share it,
  and somebody is waiting for every one of those.
- **Stopping it is one press, and opening a link is not a press.** Gmail and Yahoo require bulk
  senders to offer one-click unsubscribe — `List-Unsubscribe` with `List-Unsubscribe-Post`, under
  RFC 8058 — which the mail provider sends as a `POST` with no cookie and no antiforgery pair. And
  mail security scanners open every link in a message before its reader does, so a link that
  stopped something when opened would stop it for people who never asked.
- **A week is judged after it ends.** The figures are kept to people, as the dashboard keeps them
  by default, and a figure about people is a figure about verdicts. A week whose last visits are
  still being judged would be sent short.

## Decision

**Who.** A person with an address they confirmed, who can see at least one website — through their
standing in an account or a website granted to them, exactly as the dashboard lists them — in an
account that is being measured: in its trial, paid for, or free. A closed account, or one whose
measuring has stopped, has nothing to summarise. Whether each website is still theirs is settled
again when its figures are read, through `ResolveForAsync`, the same membership question the
dashboard asks, so somebody removed from an account between the list and the sending is told
nothing about it.

**Which week.** Monday to Monday, which is how the dashboard's charts count a week, named by the
date of its Monday. One person is sent one summary of one week; each website's days are counted
midnight to midnight on that website's own clock, exactly as its dashboard counts them, and every
figure is compared with the seven days before.

**When.** From 08:00 on the Monday after, in the zone of the first website the person can see —
for an account made by signing up, the one it was made with — and due until the Thursday, so a
service that was down on the Monday still sends it; after that the week is let go. Never before
judging has passed the end of the week on every one of the person's websites, by the same reach the
dashboard settles a visit with; a website judging never started on has nothing to wait for. A week
judged late arrives late, never short.

**What.** Each website — the busiest ten in full, then how many more — gets Visitors, Visits and
Page views beside the week before; its visitors day by day, drawn as bars with every value written
out for screen readers and the plain-text body; its five most viewed pages and five busiest
sources; who came, in the four kinds the dashboard's ring divides a period into, as counts; and
the AI companies that confirmed visits as their own, under
[0087](0087-an-ai-company-is-named-only-where-it-confirmed-the-visit.md). A change reads
"Up 12%", "Down 4%", "Level" or "Up from none", rounded exactly as the dashboard rounds it. The
subject carries the headline: "Your week on devblogs.dewiride.com: 1,234 visitors, up 12%" for one
website, "Your week: 1,255 visitors across 3 websites, up 10%" for several. A website is named by
its address and a page by its path, written as text and never as a link: a path is whatever a
visitor asked for, and a message that made one pressable would pass on somebody else's link in
this product's name. The one link to the dashboard opens it on the week the summary is about; it
opens on whichever website the reader last chose, because which website is on screen is never
written into the dashboard's address. Somebody whose websites had no visitors in either week is
sent nothing that week.

**Once.** Each person is claimed before anything is read for them, in one statement that decides
and writes together, so two passes — two engines, or one pass overrunning into the next — meet at
the person's row and exactly one of them sends. A claim a pass never let go lapses after half an
hour. The message's key names the person and the week, so a pass that resends after the mail
service accepted the first copy, but before that was written down, gets the first answer back
instead of a second message.

**At what pace.** At most 40 summaries an hour (`WeeklySummary:MostPerHour`) and 10 a pass
(`WeeklySummary:MostPerPass`), a pass every five minutes. That leaves 60 of the allowance's 100 an
hour for mail somebody is waiting for. At 40 an hour, 300 people are written to in about seven and
a half hours on a Monday, which is why everything the product says about the summary says "every
Monday" and never a time of day. Every figure is read through the telemetry store's gate
([0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)), and what a website's week holds
is read once a pass however many of its people are written to, so a Monday's sending cannot crowd
out somebody reading their dashboard.

**When it fails.** A failure ends the pass — usually the mail service being busy, which the next
pass finds recovered. The person's week is tried again after an hour, then after six, always after
everybody else due, and let go after three attempts with an error in the log: far enough apart that
a busy spell has passed, few enough that an address nothing can be delivered to is not written to
all week, and never in a way that holds anybody else up.

**Stopping it.** Every summary carries a visible "Stop these weekly emails" link and the two
RFC 8058 headers. Both carry a token: an ASP.NET Core Data Protection payload naming the person,
under the purpose `WeeklySummary.Stop.v1`, sealed with the keys the engine already keeps in
PostgreSQL. `POST /api/email/weekly-summary/stop` and `/resume` take it without a sign-in and
without the antiforgery pair, because neither a mail provider's one-click press nor a reader on a
device they are not signed in on can carry them; the token is the authority, and all it can change
is that person's summary. A token that was never one of ours and one written for somebody whose
account is gone are answered alike, and every answer says `no-store`. The visible link opens a
screen of the dashboard, `/app/emails/stop`, which asks first and stops it only when its button is
pressed, then offers the way back at once. Signed in, `GET` and `PUT /api/account/weekly-summary`
read and change the same choice from a switch on the reader's own settings. Stopping keeps the
moment it was first asked for; starting again clears it.

## Consequences

- The short list of endpoints that answer without a sign-in grows by one pair, authorised by what
  they carry rather than by who is signed in, for the reason above.
- A person's row goes with them when their account is deleted, on the same terms as the rest of the
  billing schema, and it holds only bookkeeping: whether they stopped the summary, which week was
  last sent, and the state of a claim.
- Forty an hour is the ceiling. When accounts grow past what a Monday covers, the sending quota is
  raised with Microsoft, or the mail service moves provider; Azure Communication Services Email
  retires on 30 September 2028, and quota increases during its retirement are handled case by case
  ("Azure Communication Services retirement and breaking changes guide", read 2026-12-16).
- A summary's figures come from the same questions the dashboard asks and through the same
  rounding, so a change to either changes both. The ring's division into four kinds is held to the
  dashboard's own list by a test that reads it.
- The open-source edition sends nothing on a schedule, so it has no switch on the settings screen
  and its `/app/emails/stop` sends a visitor to sign in.
