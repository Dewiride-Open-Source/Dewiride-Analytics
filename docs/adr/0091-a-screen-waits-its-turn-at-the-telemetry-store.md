# 0091 — A screen waits its turn at the telemetry store

- **Status**: accepted
- **Date**: 2026-12-16
- **Applies to**: both editions. Every question the dashboard puts to the telemetry store now takes a
  turn (`TelemetryReadGate`, settings `Dewiride:TelemetryReads`, `TELEMETRY_READS_AT_ONCE` in
  `compose.yaml`); a store with no room is answered `503` with `Retry-After`; the dashboard retries a
  read that met a busy or restarting engine and has one new sentence for when it gives up; and
  `config/clickhouse/low-resources-profile.xml` stops a read whose caller hung up. Collects nothing
  new, changes no statement, no verdict and no ruleset, and nothing in `integrations/` changes.

## Context

Opening a long range — **Last 90 days**, **This year**, **All time** — turned cards red with
"Something went wrong", and reloading four or five times eventually worked. Thirty days never failed.

The store's own log, read on the hosted service for 15 and 16 December 2026, held 66 statements
stopped with code 241 `MEMORY_LIMIT_EXCEEDED`, every one of them
`(total) memory limit exceeded: … OvercommitTracker decision: Query was selected to stop`, and no
other failure of a product statement. They came in bursts, eleven to thirteen distinct statements
failing in the same minute, because opening the overview asks fifteen to twenty-one statements at
once — one per card, and a second window for the comparison. On long ranges a statement took 64 to
124 MiB at the median and up to 234 MiB, for 1.5 to 7.3 seconds, because every card reconstructs
every visit of the range for itself.

The store is given 2 GiB by the shipped `compose.yaml`, allows itself three quarters of that, 1.5 GiB,
and holds about 0.55 GiB at rest. A statement's own limit of 1 GiB, and spilling to disk at 512 MiB,
are never reached by one statement; it is the statements together that outgrow the store, and when
they do the store stops the largest rather than spilling. Nothing in the engine limited how many
statements were asked at once: every read went to the store the moment a screen asked for it. The
dashboard never retried a read, so one stopped statement was a red card until the reader reloaded.
And a statement the engine stopped waiting for — the reader left, or switched range — ran in the
store to its end, because `cancel_http_readonly_queries_on_client_close` is off unless it is set.

## Decision

**Questions take turns.** `TelemetryReadGate` holds two kinds of turn from
`System.Threading.RateLimiting`: a `ConcurrencyLimiter` of `MostAtOnce` turns for every account
together, and a `PartitionedRateLimiter` of concurrency limiters keyed by the organisation, of
`MostAtOncePerAccount` each — left unset, one account may have every turn, which is right for an
installation with one account. Both hand turns on oldest first and keep `MostWaiting` places in line.
Every read in `ClickHouseTelemetryQueries` goes through `ReadAsync`, which holds its turns while the
statement runs and its answer is read to the end. The account's turn is taken before the store's, so
the questions an account asks beyond its share wait without holding any of the store's turns and
another account is not kept waiting behind them; `RateLimiter.CreateChained` would take both at once
and leave its inner limiters undisposed. A reader who leaves gives up their place without having used
a turn.

The shipped `MostAtOnce` is 3: above the 0.55 GiB a 2 GiB store holds at rest there is about 0.95 GiB,
and three of the heaviest statement measured come to about 0.7 GiB. The engine's background work —
judging visits, keeping months, reading sitemaps — does not take turns: each asks one statement at a
time, tries again on its next round, and has the room the turns leave.

**A store with no room is a wait, not a fault.** A refusal a pause could change is asked again: code
241 where the message names `(total)`, the memory of every statement together; 202
`TOO_MANY_SIMULTANEOUS_QUERIES`; 745 `SERVER_OVERLOADED`; and a store that cannot be reached, as while
it restarts. The pauses are half a second and then a second and a half, with every turn given back
while the question pauses; they are fixed rather than scattered because the turns already keep the
retries from reaching the store together. A statement that outgrows its own allowance
(`Query memory limit exceeded`) would outgrow it however often it was asked, so it is a fault to be
seen and is not retried. After the third refusal, or once a question has waited `MostWait` for a
turn, or when it finds the line full, the gate throws `TelemetryStoreBusyException`. It lives in
`Application` so the API can answer it without naming the driver, and
`TelemetryStoreBusyHandler : IExceptionHandler` answers it `503` with `Retry-After: 5` and a problem
document. The framework records no error for an exception a handler dealt with; the gate has already
recorded each refusal as a warning, naming the question by its method and never by anything it was
about.

`MostWait` is 30 seconds, inside both the 100 seconds a statement is allowed and the two minutes the
dashboard's proxy waits for the engine, so a reader is told the store is busy rather than that
something went wrong. A question that has its turn runs as long as a statement is allowed, however
long it waited.

**The dashboard waits too.** `ApiError` reads a `503` that names no reason of its own as busy — one
that names its reason, as a payment page the processor would not open does, keeps the sentence
written for that reason — and `502`, `504` and a `500` with no problem document, which is what the
dashboard's own proxy answers when the engine cannot be reached or does not answer, as restarting.
Every read shares one policy, the `QueryClient`'s default (`lib/queries/read-retry.ts`,
`lib/queries/cache.ts`): busy, restarting and unreachable are asked again up to twice, after
`Retry-After` where the engine sent one, capped at ten seconds, and after two and then four seconds
otherwise. A refusal — 400, 401, 403, 404, 409, 429 — is never retried, nor is
anything that changes state. A card keeps its loading state while it retries, and only after that
shows **Taking longer than usual** — "We couldn't finish this just now. Give it a moment, then try
again." Every read now hands the query's `AbortSignal` to `fetch`, so a question no screen is showing
any more is withdrawn.

**A question nobody is waiting for stops.** `cancel_http_readonly_queries_on_client_close` is set in
the profile the engine's user runs under, so the store cancels a read whose caller hung up; writes are
untouched. The chain was traced end to end. Closing a tab closes the browser's request; Next.js 16.5's
proxy destroys its request to the engine when the response it was writing closes; the engine's
`RequestAborted` is the token every `ITelemetryQueries` call carries, so a question still waiting
for a turn leaves the line, and a statement with the store has its HTTP request cancelled by the
driver, which the store now stops.

**More memory, more turns.** `TELEMETRY_READS_AT_ONCE` sets `MostAtOnce` beside `CLICKHOUSE_MEMORY`
in `.env.example` and the README: about one more turn for every further half GiB, and no more than
the processor cores, since each statement works on two of them. A deployment shared by several
accounts sets `MostAtOncePerAccount` below `MostAtOnce`.

ClickHouse's own workload scheduling was not used. It queues by concurrency and by processor time, and
its memory reservations — the one thing that would have kept these statements from outgrowing the
store together — are experimental and arrive after the 26.3 release this product runs. A store-side
limit on concurrent statements per user refuses rather than queues, and would refuse the background
work too. More memory alone moves the threshold without removing it: two people opening **All time**
together ask thirty to forty statements at once.

## Measured

A throwaway compose project was given 1,319,618 synthetic reports — 659,809 page views in 330,000
visits — over the last 365 days of one website, about 2.8 times every report the hosted service held,
and more than three times its largest website's. Judging, month-keeping and sitemap reading were
switched off, so the dashboard's questions were measured alone. Readers opened the overview in
Chromium, each screen asking sixteen questions; the store's figures are from its own
`system.query_log`.

| Store, turns                  | Range        | Readers at once | Answers refused               | Statements stopped for memory | Statement memory, median / most      | Every card filled after                                       |
| ----------------------------- | ------------ | --------------- | ----------------------------- | ----------------------------- | ------------------------------------ | ------------------------------------------------------------- |
| 2 GiB, 3 turns, as shipped    | All time     | 1               | 0                             | 0                             | —                                    | 8.9 s                                                         |
| 2 GiB, 3 turns, as shipped    | All time     | 5               | 0                             | 0 of 82                       | 177 / 456 MiB                        | 45 s                                                          |
| 2 GiB, 3 turns, as shipped    | Last 90 days | 1               | 0                             | 0                             | —                                    | 4.2 s                                                         |
| 2 GiB, 3 turns, as shipped    | Last 90 days | 5               | 0                             | 0                             | —                                    | 17–19 s                                                       |
| 2 GiB, turns opened to 64     | All time     | 5               | 80, after three attempts each | 190, all `(total)`            | 41 / 307 MiB of the 56 that finished | 126–141 s, with 16 cards showing **Taking longer than usual** |
| 6 GiB, 6 turns, 4 per account | All time     | 1               | 0                             | 0                             | —                                    | 7.5 s                                                         |
| 6 GiB, 6 turns, 4 per account | All time     | 5               | 0                             | 0 of 97                       | 181 / 451 MiB                        | 41 s                                                          |

With the turns opened wide the store failed exactly as production had. A reader who left three
seconds into opening **All time** took three statements with them, each stopped within 1.4 seconds,
and the questions still waiting for a turn never reached the store; a long read whose caller hung up
after two seconds was cancelled by the store at two seconds, code 394 `QUERY_WAS_CANCELLED`.

## Consequences

- A long range no longer fails for want of memory; it waits instead. Several readers opening a long
  range at once fill in over tens of seconds rather than turning red.
- The turns buy reliability, not speed. Six turns instead of three took the same five readers 41
  seconds rather than 45, because the time goes in every card rebuilding every visit of its range on
  its own. Making a long range quick is a separate change: keeping those visits once rather than
  rebuilding them for every card.
- The engine's background work does not take turns. Should it ever meet a full store it tries again
  on its next round, as it always has.
- `TelemetryReadGateTests` hold the turns — the limit for everybody and for one account, another
  account served while one waits, the line, the longest wait, a reader leaving, every turn given back
  after a fault and during a pause, which refusals are asked again and how each is logged;
  `StoreTurnsTests` the `503` with `Retry-After`, the settings an installation refuses to start on and
  the turns it ships with; `ServerTuningTests.A_Read_The_Engine_Hangs_Up_On_Stops_In_The_Store` the
  profile setting on a running store; and `read-retry.test.ts`, `cache.test.tsx`,
  `failure-notice.test.tsx` and `client.test.ts` the dashboard's side.
