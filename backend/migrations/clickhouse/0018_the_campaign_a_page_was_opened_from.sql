-- ---------------------------------------------------------------------------
-- 0018_the_campaign_a_page_was_opened_from — which advert or tagged link a page
-- view arrived from.
--
-- A link a site's owner places in an advert, a newsletter or a post somewhere
-- else names itself in the address it opens: utm_source, utm_medium and
-- utm_campaign by the convention every analytics tool reads, and an advertising
-- network's click identifier where the network added one of its own. The query
-- that carries them is not kept unless a site is set to keep query strings,
-- which none is by default — it can hold anything, a search or somebody's
-- address among them — so the three names and the network are read out of it as
-- a page view arrives and kept here instead, and the rest of it is not.
--
-- Only what a report reads is kept. The keyword and the version of an advert
-- (utm_term, utm_content) are not, and neither is the click identifier's value:
-- the network is established by the identifier being there at all. A value
-- holding an at sign is not kept either, because a campaign link with an
-- address in it is carrying a person rather than a campaign.
--
-- Filled for page views alone, by the edition that offers the campaign report;
-- an edition that offers none leaves every row empty, which is the one schema
-- both editions share. Empty means nothing named a campaign, and a visit's
-- campaign is the first one any page view in it named. A page view the
-- WordPress plugin reports from the site's own server, or through its no-script
-- image, carries none: it names the page without its query, deliberately, so a
-- visit only those saw is counted under no campaign.
--
-- The three names are plain text, because whoever writes a link chooses them
-- and so decides how many different ones there are. Nearly every row holds
-- none, and an empty value costs next to nothing on disk. They are kept as long
-- as the page view they arrived with.
--
-- Adding a column to a MergeTree is a metadata change. No part is rewritten and
-- no data is read, so this is safe to run against a self-hoster's existing rows
-- however many of them there are.
-- ---------------------------------------------------------------------------

ALTER TABLE events
  ADD COLUMN IF NOT EXISTS campaign_source String AFTER referrer_domain,
  ADD COLUMN IF NOT EXISTS campaign_medium String AFTER campaign_source,
  ADD COLUMN IF NOT EXISTS campaign_name String AFTER campaign_medium,

  -- The network whose click identifier the address carried, Google or
  -- Microsoft, by the names the engine stores; empty where it carried neither.
  ADD COLUMN IF NOT EXISTS ad_network LowCardinality(String) AFTER campaign_name;
