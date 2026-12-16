# 0094 — A visit is worked out once and kept as long as its reports are

- **Status**: accepted
- **Date**: 2026-12-16
- **Applies to**: both editions. Adds the telemetry store's `reconciled_events` and `reconciled_days`
  (migration `0019_reports_with_their_visit_settled.sql`) and the background work that fills them
  (`ActivityKeepingWorker` → `ActivityKeeping` → `ClickHouseActivityKeeper`, statements from
  `KeepingSqlCompiler`, settings `Dewiride:Keeping`), and every statement that counts a stretch of
  time reads them: `ClickHouseTelemetryQueries` asks which days are kept
  (`KeepingSqlCompiler.CompileCoverage`), `KeptCoverage` decides where the stretch is split, and
  `KeptReports` writes the reading. Built in two steps, each released on its own: the keeping first, in
  shadow, then the reading. Collects nothing new and changes no verdict and no ruleset. One figure
  changes on purpose, the number of visits in a stretch (below), and every month kept for the long
  ranges is counted once more (`CountingRules` 5, posts 3, pages 2). Nothing in `integrations/` or the
  tracker changes.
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
again for the comparison window. On a long range the grouping is most of what a card counting visits
costs, and the settling most of what every card costs wherever a website's server reports beside its
visitors' browsers (measured below). [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)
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

**A stretch is split once.** Before it counts a stretch, the engine reads the newest record of every
day from two days before the stretch to its last, and the day of the oldest report held — one
statement over a few hundred rows, and a read of the first rows of `events` in its own order. A day
_holds_ where its newest record carries the running fingerprint, or where it is before the oldest
report and has nothing to hold. The stretch is read from kept rows from its beginning up to the
midnight of the first day that does not hold, and from that midnight to its end from the reports,
worked out exactly as the keeper works them out, with the same reach on either side; the two parts are
put together before anything is counted, and each report lands in exactly one. The midnight is a bound
value, so the statement is the same shape whatever was kept: with everything kept, the guard on the
reports to work out is false and the store reads none of them; with nothing kept, no kept row is read.
The engine keeps the newest days first and a day is ready at 01:10 UTC two days after it, so a
stretch's unkept days are almost always its last two; anything else — the hours after a release that
changes the fingerprint, a day sent back by a correction to its reports — passes within the hour, and
meanwhile the stretch is counted from its reports from the first such day on, exactly as before.
Splitting once rather than around every unkept day keeps one shape, at the price of working out a
little more in those hours.

**A report is counted in the stretch it arrived in, a visit in the stretch it began in.** A report is
kept under the day its visit began, which is its own day or one of the two before it, so a question
that counts reports (`KeptCoverage.ForReports`) reads a day from kept rows only where that day and the
two before it hold. A visit is kept whole under the day it began, so a question that counts visits
(`ForVisits`) reads a day wherever that day holds, and takes every report of a kept visit whatever day
it arrived on. The overview's figures, pages, places, sources, devices, software, the picture over
time, reading, a post's views and every page count reports; visit shape, entry and exit pages and
campaigns count visits.

**People are found as before for reports, and by their visit for visits.** A question about people
that counts reports keeps the match it always made: each report against the span of a verdict of its
visitor. One that counts visits matches each visit to its verdict by the visitor and the instant the
visit began, the two halves of the verdict's own name, so a visit is a person's exactly when its
verdict says so, and only verdicts of visits beginning in the stretch are read.

**A month is counted as a screen counts it.** The counting of a month's figures, its posts and its
busiest pages reads the same selection of reports the screens read, with nothing kept
(`KeptCoverage.Nothing`), so a page is counted alike in a month kept for the long ranges and on any
screen. That changes the statements a month is counted by, and with them `CountingRules`: after the
release every month whose reports are still held is counted once more, as
[0064](0064-a-month-outlives-the-reports-it-was-counted-from.md) recounts any month whose rules moved.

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

**Switching it off.** `Dewiride__Keeping__Enabled: "false"` keeps nothing new, reads nothing kept and
deletes nothing kept. Nothing is lost by it: every stretch is worked out from its reports, with the
same reach and the same rule of ownership, and gives the same figures.

## The retention envelope

Unchanged. A kept row is a report, with fewer columns, and is deleted at the instant its report is. A
day's record holds a website, a day, a generation, a fingerprint, how many reports and a sum of their
hashes — no page, no visitor, nothing about any one visit — and is kept a month longer than any row it
names, so a row still held is always named by its record. Both go when the website is removed or its
account's records are deleted, before the reports do, records first, so a removal that stops part-way
never leaves a record naming rows that are gone.

At the far edge the two deletions need not land together. Each table drops a report past its twelve
months when its part is next merged, and a kept row already past them when it is written is not written
at all, so until `events` is merged a report at the very start of **All time** can be counted by a
statement that works it out and not by one that reads it kept. Nothing is kept longer than its report.

A stretch is begun only while nothing can remove its website, and one window is accepted, of the kind
[0013](0013-removing-a-website.md) accepts for verdicts. A statement already running in the store
when the engine stops runs on to its end without it, and the hold on the website ends with the
engine, so what that statement writes for a website removed in those seconds stays behind. Nothing can
read it, because no screen can ask about a website that no longer exists, and it is deleted with time
as the reports it was worked out from are.

## Measured

### Keeping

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

### Reading

**The figures, on the hosted service.** Read-only, on 2026-12-16, with every website's days kept at
one fingerprint from its first report to 14 December. Eight statements — the overview's figures,
pages, visits and campaigns, and the overview's figures, visits, sending sites and entry pages for
people — were each asked of all seven websites over three stretches ending at 13:00 UTC: the last 90
days and this year in UTC, and the last 30 days in India. Each was asked three ways: reading kept
days, working everything out with nothing kept, and as the statement the hosted service ran that day.
In all 168, reading kept days and working everything out gave the same rows. Every count of reports
was also the same as the hosted service's that day. Fifteen answers differed from it, all of them
counts of visits, which now count a visit once, in the stretch it began in, and match it to its
verdict as a whole:

| Website | Stretch                       | Visits / one-page visits / page views, that day | Now                       |
| ------- | ----------------------------- | ----------------------------------------------- | ------------------------- |
| largest | last 90 days                  | 85,136 / 77,350 / 134,656                       | 85,132 / 77,346 / 134,652 |
| largest | last 90 days, people          | 24,006 / 21,942 / 27,605                        | 23,998 / 21,953 / 27,571  |
| largest | this year                     | 87,019 / 79,051 / 136,892                       | 87,015 / 79,047 / 136,888 |
| largest | this year, people             | 25,023 / 22,843 / 28,856                        | 25,015 / 22,854 / 28,822  |
| largest | last 30 days, India           | 68,995 / 62,732 / 109,164                       | 68,990 / 62,728 / 109,157 |
| largest | last 30 days, India, people   | 18,390 / 16,830 / 20,878                        | 18,382 / 16,839 / 20,846  |
| third   | this year, people             | 1,193 / 1,053 / 1,602                           | 1,192 / 1,052 / 1,601     |
| fifth   | 90 days and this year, people | 33 / 5 / 148                                    | 33 / 5 / 147              |
| second  | 90 days and this year, people | 294 / 250 / 385                                 | 294 / 251 / 384           |

The entry pages of people moved with them, on the largest website in every stretch and on the third
this year.

**The time, on the hosted service.** The largest website's year, each statement alone, the second of
two runs:

| Card                  | That day's statement | Reading kept days |
| --------------------- | -------------------- | ----------------- |
| Overview              | 0.32 s, 55 MiB       | 0.38 s, 67 MiB    |
| Overview, people      | 0.54 s, 122 MiB      | 0.67 s, 126 MiB   |
| Pages                 | 0.48 s, 59 MiB       | 0.45 s, 71 MiB    |
| Sending sites, people | 1.05 s, 114 MiB      | 1.12 s, 114 MiB   |
| Visits                | 1.50 s, 253 MiB      | 0.51 s, 115 MiB   |
| Visits, people        | 1.47 s, 270 MiB      | 0.87 s, 127 MiB   |
| Entry pages, people   | 1.68 s, 269 MiB      | 1.05 s, 130 MiB   |
| Campaigns             | 1.33 s, 220 MiB      | 0.77 s, 115 MiB   |

No website on the hosted service reported from its own server that day, so working out whose each
report was cost it almost nothing: the cards that count reports took as long either way, up to a tenth
of a second longer reading kept days. The cards that count visits took about half the time and half
the memory.

**On the trial store.** The first website of the keeping trial, and a second made from it as a
WordPress site with a server key reports: the same reports and, for every page view, the server's own
report of delivering it, under the same name and visitor a fifth of a second earlier — 1,979,427
reports in all. Each website had a verdict for every visit kept, seven in ten of them people's. Every
statement as the engine sends it, with the shipped store's limits for one statement and two threads,
over the year to 16 December 14:00 UTC in India, each asked twice and the second timed; "worked out"
is the same statement with nothing kept, the work every statement did before.

| Card             | Browser only, worked out | Browser only, kept | With its server, worked out | With its server, kept |
| ---------------- | ------------------------ | ------------------ | --------------------------- | --------------------- |
| Overview         | 0.77 s, 180 MiB          | 0.54 s, 199 MiB    | 2.48 s, 443 MiB             | 0.58 s, 202 MiB       |
| Pages            | 0.76 s, 180 MiB          | 0.58 s, 206 MiB    | 2.63 s, 440 MiB             | 0.57 s, 209 MiB       |
| Countries        | 0.95 s, 218 MiB          | 0.59 s, 274 MiB    | 2.60 s, 438 MiB             | 0.60 s, 278 MiB       |
| Source kinds     | 3.14 s, 515 MiB          | 3.39 s, 532 MiB    | 5.14 s, 522 MiB             | 3.20 s, 524 MiB       |
| Visits           | 2.53 s, 318 MiB          | 0.46 s, 114 MiB    | 5.25 s, 485 MiB             | 0.52 s, 122 MiB       |
| Entry pages      | 2.91 s, 351 MiB          | 0.66 s, 188 MiB    | 5.46 s, 509 MiB             | 0.70 s, 196 MiB       |
| Campaigns        | 3.06 s, 327 MiB          | 0.76 s, 189 MiB    | 5.08 s, 552 MiB             | 0.67 s, 200 MiB       |
| Overview, people | 1.38 s, 403 MiB          | 1.12 s, 407 MiB    | 3.04 s, 473 MiB             | 1.24 s, 407 MiB       |
| Visits, people   | 4.23 s, 404 MiB          | 1.12 s, 408 MiB    | 6.14 s, 517 MiB             | 1.35 s, 400 MiB       |

The fourteen statements of the overview's people-only cards, asked three at a time as the shipped
turns allow, from the first asked to the last answered:

| Website         | Worked out                         | Kept                               |
| --------------- | ---------------------------------- | ---------------------------------- |
| Browser only    | 15.6 s, 35.2 s of the store's time | 10.1 s, 20.3 s of the store's time |
| With its server | 36.7 s, 96.8 s of the store's time | 11.2 s, 23.0 s of the store's time |

Reading kept days takes the settling of identity and the grouping into visits out of every card, and
what is left is each card's own counting. That is now most of the cost, and it is the same with or
without kept rows. On the trial year, matching each report to its visitor's verdicts made every
people-only card ask about 400 MiB, and the sources cards' work on every report's referrer about three
seconds and 520 MiB.

## What it does not do

- Live, a single visit, the visit list and its nine facts, and the verdicts read reports as before:
  each reads a few hours or one visit, where nothing kept would save anything.
- The people-only cards still match every report to its visitor's verdicts, and the sources cards
  still read every report's referrer. On a website three times the hosted service's largest, three
  people-only cards at once ask about 1.2 GiB, more than the shipped 2 GiB store has free beside what
  it holds at rest. There [0091](0091-a-screen-waits-its-turn-at-the-telemetry-store.md)'s turns wait
  and ask again, a card still refused says it is taking longer than usual, and giving the store more
  memory, as that record describes, is the remedy. This was so before kept rows were read, and is
  unchanged by them.

## Consequences

- The telemetry store holds a second copy of every report's countable columns for as long as it holds
  the report.
- After a release, each website's held days are worked out over the following hours, the newest first,
  14 days a run; for the trial's year that is 22.6 seconds of the store's time spread over about two
  hours, with every run in that time comparing the website's tallies once more, about a second each.
  From then on, one statement a day per website, an hourly tally, and the deletion of replaced
  generations.
- A statement that fails leaves its days as they were, logs an error naming the website and the days,
  and is tried again on a later run, as above; the days after it are kept regardless, and screens count
  the days it left from their reports meanwhile.
- A correction made by hand to reports already kept is found by the next hourly comparison, and screens
  count the days it reached from their reports until they are worked out again.
- Every question about a stretch asks the store one small statement first: which of its days are kept.
- The visits of a stretch no longer include those under way when it began — a few in tens of thousands
  on the hosted service — and a people-only count of visits matches each visit to its verdict whole.
  Every count of reports is unchanged.
- After the release, every month whose reports are still held is counted once more.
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
- `KeptCoverageTests` hold where a stretch is split and which generations it reads;
  `KeepingSqlCompilerTests.Kept_Coverage` and `A_Fingerprint_Names_One_Way_Of_Working_A_Day_Out` the
  question of which days are kept and the fingerprint; `AnalyticsSqlCompilerTests` and
  `ConsolidationSqlCompilerTests` every statement that reads kept rows; and, against real stores,
  `KeptReadingTests` every card counted from kept days equal to the same card worked out from its
  reports, in three time zones and over stretches crossing their midnights, a day kept by another build
  read from its reports, a question asked while its days are worked out again counting every report
  once, and a report deleted from a kept day counted nowhere once the day is worked out again.
