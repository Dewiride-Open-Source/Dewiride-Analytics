-- ---------------------------------------------------------------------------
-- 0019_reports_with_their_visit_settled — every report again, with whose it
-- was and its place in its visit already worked out, kept a day at a time.
--
-- Every screen that counts a stretch of time needs two things worked out before
-- it counts anything: whose each report was, once the reporter on a site's own
-- server and the tracker in the browser have been reconciled (ReconciledEvents
-- in the engine), and which visit each report belongs to (VisitGrouping). Both
-- depend on every report of the stretch, which makes them the costly part of
-- counting a long one. Once a day's visits are over nothing that arrives later
-- changes either answer, so the engine works them out once, a day at a time,
-- and keeps them here.
--
-- Nothing new is collected. A row is a report of 0001's, keeping only the
-- columns the screens count from — never the address it came from, the user
-- agent, or anything else the reconciliation does not need — plus four values
-- worked out from reports already held: whose it was settled to be
-- (visitor_key, which is the key of the visitor's own browser wherever the two
-- halves were reconciled), when the visit it belongs to began (empty for a
-- report that belongs to no visit), whether it is the report that stands for a
-- page that visit opened, and whether it is a second account of a page another
-- surface already reported. It is deleted twelve months after the report it
-- copies arrived, by the same rule 0001 deletes the report.
--
-- A row is kept under the UTC day its visit began, or under its own UTC day
-- where it belongs to no visit (owned_day), so a visit is always kept whole,
-- under one day, however late its last report arrived. A day is worked out
-- from the reports of a whole visit either side of it, and of the half hour
-- beyond that which settles whose each of them was: everything that decides
-- any visit beginning on it, so working one out again gives the same rows.
--
-- Each working-out is written under a generation of its own, and
-- reconciled_days records, for each website and day, the newest generation and
-- how it was worked out: a fingerprint of the statement that wrote it and of the
-- two lengths it depends on, and how many reports it was worked out from with a
-- sum of their hashes. A day's rows may be read only of the generation its
-- newest record names, and only where that record's fingerprint is the one the
-- running engine would write; any other day is worked out from its reports. So
-- a release that changes how the work is done, and a correction to the reports
-- beneath a day, each send the day back to its reports until the engine has
-- worked it out anew — never to rows that no longer describe them. A
-- generation a newer one replaced is deleted half an hour after it was
-- replaced, once no question that began before the switch can still be
-- reading it.
--
-- The two tables are kept in this store together, rather than the record in
-- the control plane, so that restoring either store from a backup restores a
-- day's rows and the record naming them as one.
--
-- reconciled_events is laid out as events is, by month and by website and
-- instant, so a stretch is read the way 0001 reads one. reconciled_days is a
-- ReplacingMergeTree on kept_at, sorted by website and day; readers take the
-- newest record of each day themselves rather than wait for a merge.
--
-- Touches no existing row, and is safe to run again. There is no backfill
-- here: the engine works out every day still held itself, from its first run
-- on, the newest first and a few days per website per run. The decision and
-- its measured cost are ADR 0094.
-- ---------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS reconciled_events
(
  site_id                  UUID,

  -- The UTC day the row is kept under, and the working-out that wrote it.
  owned_day                Date,
  generation               UUID,

  -- The report, as 0001 holds it.
  event_id                 UUID,
  server_ts                DateTime64(3, 'UTC'),
  kind                     Enum8('PageView' = 1, 'Engagement' = 2, 'Exit' = 3, 'Action' = 4),
  surface                  Enum8(
                             'Unknown' = 0,
                             'BrowserTracker' = 1,
                             'NoScriptPixel' = 2,
                             'CloudflareWorker' = 3,
                             'WordPressPlugin' = 4,
                             'NetlifyEdge' = 5,
                             'VercelEdge' = 6,
                             'AspNetCoreMiddleware' = 7,
                             'NextJsMiddleware' = 8,
                             'LogImport' = 9,
                             'ServerSide' = 10),

  -- Whose it was, once the two halves of the measurement were reconciled.
  visitor_key              String,

  path                     String,
  referrer                 String,
  referrer_domain          LowCardinality(String),
  campaign_source          String,
  campaign_medium          String,
  campaign_name            String,
  ad_network               LowCardinality(String),
  country_code             LowCardinality(String),
  city                     String,
  autonomous_system        UInt32,
  network_owner            LowCardinality(String),
  device_class             Enum8('Unknown' = 0, 'Phone' = 1, 'Tablet' = 2, 'Desktop' = 3, 'Other' = 4),
  browser_family           LowCardinality(String),
  operating_system         LowCardinality(String),
  engaged_ms               Nullable(Int32),
  scroll_depth_percent     Nullable(UInt8),
  had_pointer_interaction  Enum8('Unobserved' = 0, 'No' = 1, 'Yes' = 2),
  had_keyboard_interaction Enum8('Unobserved' = 0, 'No' = 1, 'Yes' = 2),

  -- Its place in its visit: when the visit began, empty where it belongs to
  -- none; whether it is the report that stands for a page the visit opened;
  -- and whether it is a second account of a page already reported.
  visit_started_at         Nullable(DateTime64(3, 'UTC')),
  opens_page               Bool,
  is_second_sighting       Bool
)
ENGINE = MergeTree
PARTITION BY toYYYYMM(server_ts)
ORDER BY (site_id, server_ts, event_id)
TTL toDateTime(server_ts) + INTERVAL 12 MONTH
SETTINGS index_granularity = 8192, merge_with_ttl_timeout = 3600;

CREATE TABLE IF NOT EXISTS reconciled_days
(
  site_id                  UUID,
  day                      Date,

  -- The rows a reader takes for the day.
  generation               UUID,

  -- How they were worked out, and from what: the fingerprint of the statement
  -- and of the two lengths it depends on, and how many reports the day's own
  -- working-out reads with the sum of their hashes, compared later with the
  -- same tally of the reports held then. Kept a month longer than any row it
  -- names, so a row still held is always named by its day's record.
  fingerprint              String,
  reports                  UInt64,
  checksum                 UInt64,
  kept_at                  DateTime64(3, 'UTC')
)
ENGINE = ReplacingMergeTree(kept_at)
PARTITION BY toYear(day)
ORDER BY (site_id, day)
TTL day + INTERVAL 13 MONTH
SETTINGS index_granularity = 8192;
