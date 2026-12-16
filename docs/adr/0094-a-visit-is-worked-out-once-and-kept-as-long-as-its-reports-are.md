# 0094 — A visit is worked out once and kept as long as its reports are

- **Status**: accepted
- **Date**: 2026-12-16
- **Applies to**: both editions. Adds the telemetry store's `reconciled_events` and `reconciled_days`
  (migration `0019_reports_with_their_visit_settled.sql`) and the background work that fills them
  (`ActivityKeepingWorker` → `ActivityKeeping` → `ClickHouseActivityKeeper`, statements from
  `KeepingSqlCompiler`, settings `Dewiride:Keeping`). **No screen reads them yet.** This is the first
  of two steps: what is kept is built and checked here, and the screens count from it in the step that
  revises this record. Collects nothing new, changes no statement a screen asks, no verdict and no
  ruleset, and nothing in `integrations/` or the tracker changes.
- **Follows**: [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md), whose turns made a long
  range wait instead of fail, and named keeping visits once as what would make it quick.
- **Rests on**: [0035](0035-a-visit-is-judged-on-all-of-itself.md), whose one-day reach is everything
  that decides a visit, and [0019](0019-a-window-that-opens-inside-a-visit.md), whose argument that
  reading further back changes nothing already settled is what makes working a day out again give the
  same rows.
- **Extends**: [0013](0013-removing-a-website.md), whose removal of a website now also removes its
  kept days.

## Context

Every card that counts a stretch of time — the overview's figures, pages, places, sources, devices,
software, the picture over time, a post's views, campaigns, visit shape and flow, the list of visits
— starts from the same two pieces of work over every report of the stretch: settling whose each
report was, once a website's server and the visitor's browser have both reported the same page
(`ReconciledEvents.Reconciliation`, a dozen window sorts and an `ASOF` join), and grouping the reports
into visits (`VisitGrouping`, six more). Both are done again by every card on every opening, and
again for the comparison window. On a long range that work is the whole cost: [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)
measured **All time** for a website holding 1.32 million reports, more than three times the hosted
service's largest, at 8.9 seconds for one reader and 45 for five, with the store's turns keeping it
from failing rather than making it quick.

Yet the answer only ever changes for the newest day. Once a day's visits are over and its last
reports have arrived, whose each report was and which visit it belongs to are settled for good. So
the engine works them out once, a day at a time, and keeps them.

## Decision

**What is kept.** `reconciled_events` holds one row per report held in `events`: the columns the
screens count from (`KeepingSqlCompiler.Read` without `correlation_id`, which only the settling
reads), `visitor_key` as the settling decided it, and the report's place in its visit —
`visit_started_at` (empty where it belongs to no visit), `opens_page` and `is_second_sighting`, as
`VisitGrouping` gives them. Never the network address, the user agent, or anything else. The table is
laid out as `events` is — by month, website and instant — and each row is deleted twelve months after
its report arrived, by the same rule that deletes the report.

**Whose day a row is.** A row belongs to the UTC day its visit began (`owned_day`), or to its own day
when it belongs to no visit, so a visit is kept whole under one day however late its last report
came. A day is worked out from the reports between `VisitorKeys.LongestVisit` and half an hour before
its first instant, and those plus the idle timeout after its last (`DaysToKeep.ReadsFrom`, `ReadsTo`).
The half hour is `EchoedDeliveries.Settled`: how long after a report everything that can decide whose
it was has arrived, and so the furthest a report given to a visitor's key by a browser's answer lies
from that key's own reports. A visit beginning in a day's last half hour can therefore be under the
next day's key and run on to half an hour past that key's day, and whose its last reports were is
settled half an hour later still; the idle timeout, which `ClassificationOptions` never lets be
shorter than the half hour, covers the second. The reach before the day is wider by the same half
hour, which is more than it needs, and keeps the two ends alike. Working the day out again from the
same reports therefore keeps the same rows, and the days of any stretch add up to its reports exactly
once.

**When a day is kept.** A day is ready once the last instant its working-out reads is ten minutes in
the past (`DaysToKeep.LastSettled`) — with the shipped idle timeout, at 01:10 UTC two days after it —
and workable while every report it reads is still held (`DaysToKeep.Countable`). Every five minutes,
for each website, the engine chooses up to 14 days that
are not kept, or were kept by other statements, or whose reports have changed, the newest first
because they are read most often; it shares them into statements of at most seven neighbouring days
and at most 200,000 tallied reports (`ReportsPerStatement`), and writes each statement's days as a new
generation. A day without a report is kept too, as a record with nothing under it, so a quiet stretch
never splits a range into pieces worked out from their reports. Each statement asks the store for one
thread and ten minutes at most, as the counting of a month does, and is written only while the
website still exists.

**How a kept day is known to describe its reports.** Each day's record carries a fingerprint — SHA-256
of the keeping statement, the tallying statement, the idle timeout and the longest visit — and a tally
of the reports its working-out read: their number and the sum of `cityHash64` over every column read.
A release that changes how the work is done changes the fingerprint, and every day is worked out again
before anything trusts it; no version number has to be remembered. Once an hour the engine tallies
every report a website holds by the days whose working-out reads it, which for the website measured
below takes about a second a year, and a day whose tally moved — a report arriving late, a hand
correction, a removal — is worked out again on that run. The tally is taken before the statement that
keeps the day, never after, so a correction landing in between leaves a mismatch to find rather than
one recorded as already included. Between comparisons a kept day is taken as unchanged, so a
comparison counts as made only when its run caught up: while the days it finds are more than a run
works out, or one of them fails, every run compares again, and a correction across two months is
worked through in under an hour rather than in five.

**A website that keeps failing is tried less often.** A run that fails for a website — a stretch of
its days, or anything before them — is tried again on the next run, and if it fails again the website
is passed over for one run, then three, then seven, and at most for one run fewer than the time
between comparisons, so it is still tried once an hour. What made it fail may pass, and a day too
large for the store to work out costs one attempt an hour rather than one every five minutes. A run
that succeeds ends the setback, and a restart forgets it.

**Which rows are read, and when old ones go.** Every statement writes under its own generation, a
version 7 UUID, and `reconciled_days` — a `ReplacingMergeTree` on `kept_at` — records the newest. A
day's rows may be read only of the generation its newest record names, by `(kept_at, generation)`,
and only where that record's fingerprint is the running engine's; any other day is worked out from
its reports. Rows of a generation a newer one replaced are deleted half an hour after the newer record
was written (`GenerationsToClear.Grace`), so a question that read the old record just before the
switch still finds what it was promised; a generation no record names is one that stopped before
recording itself, and goes half an hour after it began. The deletion is one lightweight `DELETE` per
website with the days and generations bound as two lists, because a mutation may not read another
table while it runs.

**A report stored twice is kept twice.** The statement reads the settled reports twice — once to
group them, once to keep them — because the store works a common table expression out again wherever
it is named, and the two readings are matched report for report. Nothing writes a report twice, but
nothing in the store forbids it, and matched by identifier alone _n_ copies would become _n_² rows. So
each copy is numbered among the reports sharing its identifier, in the order of a hash of everything
read, and matched by identifier and number: a report is kept exactly as often as it is stored, which
is as often as every screen counts it.

**Two departures from the plan, both deliberate.**

- _The record of kept days lives beside the rows, in the telemetry store, not in PostgreSQL._ A backup
  restored into one store alone would otherwise name generations that do not exist, or leave rows no
  record names, and a screen would read zeros with nothing to say they were wrong. Kept together, a
  restore brings back a day's rows and the record naming them as one, and a reader can resolve both in
  the statement it already sends.
- _The work takes no turns at the gate and holds no lock._ [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)'s
  turns are for people waiting at a screen; background work asks one statement at a time and is
  bounded by the size of its statements instead. Two engines working the same day — not the shipped
  shape, but nothing prevents it — each write a whole generation, the newest record wins, and the
  other generation is cleared as replaced; nothing is counted twice, because nothing reads two
  generations of one day.

**Switching it off.** `Dewiride__Keeping__Enabled: "false"` keeps nothing new and deletes nothing
kept. Nothing is lost by it: every day can still be worked out from its reports.

## The retention envelope

Unchanged. A kept row is a report, with fewer columns, and is deleted at the instant its report is. A
day's record holds a website, a day, a generation, a fingerprint, how many reports and a sum of their
hashes — no page, no visitor, nothing about any one visit — and is kept a month longer than any row it
names, so a row still held is always named by its record. Both go when the website is removed or its
account's records are deleted, before the reports do, records first, so a removal that stops part-way
never leaves a record naming rows that are gone.

A stretch is begun only while nothing can remove its website, and one window is accepted, of the kind
[0013](0013-removing-a-website.md) accepts for verdicts. A statement already running in the store
when the engine stops runs on to its end without it, and the hold on the website ends with the
engine, so what that statement writes for a website removed in those seconds stays behind. Nothing can
read it, because no screen can ask about a website that no longer exists, and it is deleted with time
as the reports it was worked out from are.

## Measured

On a throwaway ClickHouse 26.3 store, with the statements exactly as the engine sends them, one thread
each. The first website comes from [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)'s
generator: 1,319,520 synthetic reports over 365 days, now under one identifier each, and 1,100 copies
of them described below. That is more than three times the 391,135 reports the hosted service's
largest website held on 2026-12-16, but about 3,600 a day, under a third of the 12,400 a day it
received in the first half of December. The second has 131,000 reports a day for ten days, about
ten times that website's December day.

| Website           | Work                                      | Store time                      | Memory                   |
| ----------------- | ----------------------------------------- | ------------------------------- | ------------------------ |
| 3,600 reports/day | keep one week                             | 0.52 s                          | 66 MiB                   |
| 3,600 reports/day | keep the whole year, 52 weekly statements | 22.6 s in total, slowest 0.51 s | 58 MiB mean, 70 MiB most |
| 3,600 reports/day | tally the whole year                      | 1.0 s                           | 14 MiB                   |
| 131,000/day       | keep one day                              | 2.7 s                           | 237 MiB                  |
| 131,000/day       | keep two days                             | 3.5 s                           | 418 MiB                  |
| 131,000/day       | keep three days                           | 4.8 s                           | 501 MiB                  |
| 131,000/day       | tally a week                              | 0.9 s                           | 17 MiB                   |

A statement's memory came to about 23 MiB plus half a MiB for every thousand reports tallied for its
days, and less where its days share reports. `ReportsPerStatement` is therefore 200,000, which holds a
statement near 130 MiB — about a tenth of the 1.5 GiB the shipped store allows itself. A website whose
single day tallies more is worked out a day at a time, on its own.

On the hosted service, the first run after the release kept the newest 14 days of all seven websites,
its records written between 12:27:28 and 12:27:37 UTC on 2026-12-16: 209,467 rows, the largest
website's December in three statements of four, four and six days, tallying 150,304 to 196,255 reports
each. The next run, five minutes later, went two weeks further back, the largest website's November a
week to a statement.

Every row kept was checked against the reports. A thousand reports stored twice and a hundred stored
again with one column changed were each kept exactly as often as they were stored; so was every
report of the year; every report of the week's inner days was kept; and the rows kept for each day
carried the same visits, pages opened and second sightings as the grouping read directly.

Before the copies were numbered, a store holding repeated identifiers multiplied rows: the first trial,
whose generator repeated identifiers, wrote 116,524 rows for a week of 24,967 reports. The hosted
service held 478,851 reports under as many identifiers, read on 2026-12-16, so nothing kept there would
have been affected.

The kept rows took 55 bytes a row on disk beside the reports' 69 on the trial store. On the hosted
service the reports take 40 MiB for 481,294 rows, so the copy adds a few tens of MiB.

## What it does not do yet

- **No screen reads the kept rows.** In the next step a range's cards take the kept rows of every day
  whose newest record carries the running fingerprint, work the remaining days — usually the newest
  one or two — out from their reports with the same reach and the same rule of ownership, and group
  kept rows into visits by `(visitor_key, visit_started_at)` instead of grouping again.
- **One number will change then, on purpose.** A range's cards read reports from the range's first
  instant, so a visit already under way at that instant is counted inside the range as a remainder
  beginning there — the defect [0019](0019-a-window-that-opens-inside-a-visit.md) removed from judging.
  Under the rule of ownership a visit is counted once, in the range it began in. The difference will be
  measured on the hosted service, and kept and worked-out answers compared website by website, before
  any screen changes.
- Live, a single visit, the visit list's nine facts and the verdicts are not touched by either step.

## Consequences

- The telemetry store holds a second copy of every report's countable columns for as long as it holds
  the report.
- After a release, each website's held days are worked out over the following hours, the newest first,
  14 days a run; for the trial's year that is 22.6 seconds of the store's time spread over about two
  hours, with every run in that time comparing the website's tallies once more, about a second each.
  From then on, one statement a day per website, an hourly tally, and the deletion of replaced
  generations.
- A statement that fails leaves its days as they were, logs an error naming the website and the days,
  and is tried again on a later run, as above; the days after it are kept regardless, and no screen is
  affected.
- A correction made by hand to reports already kept is found by the next hourly comparison.
- `KeepingSqlCompilerTests` hold the statements; `DaysToKeepTests` which days are ready, chosen and
  shared into statements; `GenerationsToClearTests` which rows go and when; `ActivityKeepingTests` (in
  `Application.Tests`) a run, its order, its failures and how far it got; `ActivityKeepingWorkerTests`
  the rounds, the hourly comparison, a comparison made again until it catches up, the setbacks of a
  website that keeps failing, and stopping; and, against real stores, `ActivityKeepingTests` every report kept
  once with its visit and its owner, every settled day recorded with its own tally, the overview counted
  from kept rows equal to the overview counted from reports, a report stored twice kept twice, a day
  worked out again keeping the same rows, a late report sending exactly the days that read it back to
  be worked out, and replaced rows cleared after the grace;
  `TelemetrySchemaTests.Kept_Activity_Expires_With_Its_Reports_And_Holds_Nothing_More` and
  `A_Kept_Day_Is_Read_From_Its_Newest_Record_Which_Outlasts_Its_Rows` the tables; and
  `TelemetryPurgeTests.The_Days_Kept_For_A_Site_Go_With_It_And_Nobody_Elses_Do` the removal.
