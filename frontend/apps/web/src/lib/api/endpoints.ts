import { EVERY_JOURNEY, type JourneyFilters, narrowingParams } from '@/lib/analytics/journeys';
import { type Population, withPopulation } from '@/lib/analytics/people-only';
import type {
  AllTimeGranularity,
  AnalyticsWindow,
  Granularity,
  PeriodGranularity,
} from '@/lib/analytics/period';
import { DEFAULT_POSTS_ORDER, type PagesListing, type PostsListing } from '@/lib/analytics/posts';
import { discardResource, readResource, submitResource } from './client';
import {
  type ActionGrouping,
  type Actions,
  type AiCrawlers,
  type AllPages,
  type AllTime,
  type AllTimeSeries,
  type AllTimeTraffic,
  actionsSchema,
  aiCrawlersSchema,
  allPagesSchema,
  allTimeSchema,
  allTimeSeriesSchema,
  allTimeTrafficSchema,
  type Devices,
  devicesSchema,
  type Engagement,
  type EngagementRanking,
  engagementSchema,
  type Insights,
  type InsightsPosts,
  type Installation,
  type InvitationPreview,
  type IssuedServerKey,
  insightsPostsSchema,
  insightsSchema,
  installationSchema,
  invitationPreviewSchema,
  issuedServerKeySchema,
  type Join,
  joinSchema,
  type Live,
  type LiveTrail,
  type LocationGrouping,
  type Locations,
  liveSchema,
  liveTrailSchema,
  locationsSchema,
  type Organization,
  type OrganizationRole,
  type Overview,
  organizationSchema,
  overviewSchema,
  type PageEngagement,
  type Pages,
  type PostInsights,
  type PostsPage,
  pageEngagementSchema,
  pagesSchema,
  postInsightsSchema,
  postsPageSchema,
  type Series,
  type SeriesMetric,
  type ServerKey,
  type Session,
  type SignedInUser,
  type Site,
  type SitemapStatus,
  type SiteSettings,
  type Software,
  type SoftwareGrouping,
  type SourceCrawlers,
  type SourceListing,
  type Sources,
  seriesSchema,
  serverKeysSchema,
  sessionSchema,
  signedInUserSchema,
  sitemapStatusSchema,
  siteSchema,
  siteSettingsSchema,
  sitesSchema,
  softwareSchema,
  sourceCrawlersSchema,
  sourcesSchema,
  type Traffic,
  type TrafficSeries,
  trafficSchema,
  trafficSeriesSchema,
  type VisitFacets,
  type VisitJourney,
  type VisitPages,
  type VisitPosition,
  type Visits,
  type VisitTotals,
  visitFacetsSchema,
  visitJourneySchema,
  visitPagesSchema,
  visitsSchema,
  visitTotalsSchema,
} from './schemas';

/**
 * Every question this dashboard asks the engine, in one place.
 *
 * Screens call these rather than assembling addresses, so an address exists in exactly one file
 * and a change to the engine's shape is a change to this one.
 */

const SESSION = '/api/session';
const SETUP = '/api/setup';
const SITES = '/api/sites';
const PASSWORD_RESET = '/api/password-reset';
const ORGANIZATION = '/api/organization';
const ACCOUNT = '/api/account';
const INVITATIONS = '/api/invitations';
const CLOSURE = `${ORGANIZATION}/closure`;

/** What is known before anybody has done anything: has this install an owner, and who is here. */
export function describeSession(signal?: AbortSignal): Promise<Session> {
  return readResource(SESSION, sessionSchema, signal);
}

export interface Credentials {
  readonly emailAddress: string;
  readonly password: string;
  readonly staySignedIn: boolean;
}

export function signIn(credentials: Credentials, proof: string): Promise<Session> {
  return submitResource(SESSION, 'POST', proof, sessionSchema, credentials);
}

export function signOut(proof: string): Promise<Session> {
  return submitResource(SESSION, 'DELETE', proof, sessionSchema);
}

/** Everything the setup screen collects the first and only time it is used. */
export interface InstallationDetails {
  readonly emailAddress: string;
  readonly password: string;
  readonly displayName: string | null;
  readonly organizationName: string;
  readonly siteDomain: string;
  readonly timeZoneId: string;
}

export function claimInstall(details: InstallationDetails, proof: string): Promise<Installation> {
  return submitResource(SETUP, 'POST', proof, installationSchema, details);
}

/**
 * Asks for a way back into an account.
 *
 * The engine accepts this whether or not the address belongs to an account, and answers with
 * nothing either way, so there is no outcome to read and nothing a screen could say beyond what it
 * would have said anyway.
 */
export function beginPasswordReset(emailAddress: string, proof: string): Promise<void> {
  return discardResource(PASSWORD_RESET, 'POST', proof, { emailAddress });
}

/** What somebody who followed a reset link sends back. */
export interface ChosenPassword {
  /** The address the link was sent to, carried in the link rather than typed again. */
  readonly emailAddress: string;
  /** The token from the link, exactly as it arrived. */
  readonly token: string;
  readonly password: string;
}

/** Sets a new password for somebody holding a link that still works. */
export function completePasswordReset(chosen: ChosenPassword, proof: string): Promise<void> {
  return discardResource(`${PASSWORD_RESET}/complete`, 'POST', proof, chosen);
}

export function listSites(signal?: AbortSignal): Promise<Site[]> {
  return readResource(SITES, sitesSchema, signal);
}

export function readOverview(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  signal?: AbortSignal,
): Promise<Overview> {
  return readResource(
    `${siteAddress(siteId)}/overview?${asking(window, population)}`,
    overviewSchema,
    signal,
  );
}

export function readSeries(
  siteId: string,
  metric: SeriesMetric,
  window: AnalyticsWindow,
  population: Population,
  granularity: Granularity,
  signal?: AbortSignal,
): Promise<Series> {
  const asked = new URLSearchParams({ metric, granularity });

  return readResource(
    `${siteAddress(siteId)}/series?${asked}&${asking(window, population)}`,
    seriesSchema,
    signal,
  );
}

/** An address asked about one population alone: plain under everybody, with no bare question mark. */
function ofPopulation(address: string, population: Population): string {
  const asked = withPopulation(new URLSearchParams(), population).toString();

  return asked.length === 0 ? address : `${address}?${asked}`;
}

/**
 * A website's whole record, for one population: its headline totals across it, where it begins,
 * and the months it leaves out and why.
 *
 * No window. All time is every month the engine holds, and the engine decides which those are.
 */
export function readAllTime(
  siteId: string,
  population: Population,
  signal?: AbortSignal,
): Promise<AllTime> {
  return readResource(
    ofPopulation(`${siteAddress(siteId)}/all-time`, population),
    allTimeSchema,
    signal,
  );
}

/**
 * What a website's whole record says, for one population: its totals, the day and the times it was
 * read most, and every month of it. No window, for the reason all time has none.
 */
export function readInsights(
  siteId: string,
  population: Population,
  signal?: AbortSignal,
): Promise<Insights> {
  return readResource(
    ofPopulation(`${siteAddress(siteId)}/insights`, population),
    insightsSchema,
    signal,
  );
}

/**
 * A website's posts as its whole record reads them, for one population: how many there are, the
 * newest and the one read most with their views, and the days it posted on over the last twelve
 * months. No window, for the reason all time has none.
 */
export function readInsightsPosts(
  siteId: string,
  population: Population,
  signal?: AbortSignal,
): Promise<InsightsPosts> {
  return readResource(
    ofPopulation(`${siteAddress(siteId)}/insights/posts`, population),
    insightsPostsSchema,
    signal,
  );
}

/**
 * One page of a website's posts, for one population: each with its views across the whole record,
 * how many the sitemap lists and how many hold what was searched for. No window, for the reason all
 * time has none.
 *
 * What was searched for is only ever a value in the question, written by the browser's own rules
 * for an address, so whatever was typed reads back exactly as it was. A search of nothing and the
 * order a list is read in by default are left unsaid, as everybody is; where the page begins and how
 * many it holds are always said.
 */
export function readPostsPage(
  siteId: string,
  population: Population,
  { search, order, limit, offset }: PostsListing,
  signal?: AbortSignal,
): Promise<PostsPage> {
  const asked = new URLSearchParams();

  if (search !== '') {
    asked.set('search', search);
  }

  if (order !== DEFAULT_POSTS_ORDER) {
    asked.set('order', order);
  }

  asked.set('limit', String(limit));
  asked.set('offset', String(offset));

  return readResource(
    `${siteAddress(siteId)}/posts?${withPopulation(asked, population)}`,
    postsPageSchema,
    signal,
  );
}

/**
 * One page of the list of every page of a website, for one population: each with its views across
 * the whole record, the most viewed first, with how many there are, or how many hold every word
 * searched for. No window, for the reason all time has none.
 *
 * What was searched for is only ever a value in the question, as it is for the posts. A search of
 * nothing is left unsaid, as everybody is; where the page begins and how many it holds are always
 * said.
 */
export function readAllPages(
  siteId: string,
  population: Population,
  { search, limit, offset }: PagesListing,
  signal?: AbortSignal,
): Promise<AllPages> {
  const asked = new URLSearchParams();

  if (search !== '') {
    asked.set('search', search);
  }

  asked.set('limit', String(limit));
  asked.set('offset', String(offset));

  return readResource(
    `${siteAddress(siteId)}/insights/pages?${withPopulation(asked, population)}`,
    allPagesSchema,
    signal,
  );
}

/**
 * One post's whole record, for one population: the post as Insights names it, every month of its
 * life, and its recent weeks a day at a time. No window, for the reason all time has none.
 *
 * The post is named by the path Insights listed it under, written into the question by the
 * browser's own rules for an address, so the engine reads back exactly what was listed.
 */
export function readPostInsights(
  siteId: string,
  path: string,
  population: Population,
  signal?: AbortSignal,
): Promise<PostInsights> {
  const asked = withPopulation(new URLSearchParams({ path }), population);

  return readResource(`${siteAddress(siteId)}/insights/post?${asked}`, postInsightsSchema, signal);
}

/**
 * One post's views across a period, counted in buckets of the given size, for one population.
 *
 * Named first, by the path Insights listed it under, as its record is. Never asked by the year: all
 * time is the one period cut by the year, and its picture of a post is drawn from the months the
 * post's record already holds.
 */
export function readPostSeries(
  siteId: string,
  path: string,
  window: AnalyticsWindow,
  population: Population,
  granularity: PeriodGranularity,
  signal?: AbortSignal,
): Promise<Series> {
  const asked = new URLSearchParams({ path, granularity });

  return readResource(
    `${siteAddress(siteId)}/insights/post/series?${asked}&${asking(window, population)}`,
    seriesSchema,
    signal,
  );
}

/** One measure across all time, month by month or year by year, for one population. */
export function readAllTimeSeries(
  siteId: string,
  metric: SeriesMetric,
  granularity: AllTimeGranularity,
  population: Population,
  signal?: AbortSignal,
): Promise<AllTimeSeries> {
  const asked = withPopulation(new URLSearchParams({ metric, granularity }), population);

  return readResource(
    `${siteAddress(siteId)}/all-time/series?${asked}`,
    allTimeSeriesSchema,
    signal,
  );
}

/**
 * What generated a website's traffic across all time, month by month or year by year.
 *
 * Asked of no population, as a period's is: a verdict already says who each visit was.
 */
export function readAllTimeTraffic(
  siteId: string,
  granularity: AllTimeGranularity,
  signal?: AbortSignal,
): Promise<AllTimeTraffic> {
  return readResource(
    `${siteAddress(siteId)}/all-time/traffic/series?${new URLSearchParams({ granularity })}`,
    allTimeTrafficSchema,
    signal,
  );
}

/**
 * One slice of the pages a period's traffic went to, busiest first.
 *
 * How many to bring back and where to start are the screen's decisions, as they are for visits.
 * The answer also describes the whole period, so one slice still reports honest shares and still
 * knows how much of the list is ahead of it.
 */
export function readPages(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Pages> {
  const asked = new URLSearchParams({ limit: String(limit), offset: String(offset) });

  return readResource(
    `${siteAddress(siteId)}/pages?${asked}&${asking(window, population)}`,
    pagesSchema,
    signal,
  );
}

/**
 * One slice of the places a period's audience was in, busiest first.
 *
 * Read exactly like the page list, including the figures that describe the whole period rather
 * than the slice, so both cards can be moved through on the same terms.
 */
export function readLocations(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: LocationGrouping,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Locations> {
  const asked = new URLSearchParams({
    grouping,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/locations?${asked}&${asking(window, population)}`,
    locationsSchema,
    signal,
  );
}

/**
 * One slice of where a period's visitors came from, busiest first.
 *
 * Read exactly like the place list, including the figures that describe the whole period rather
 * than the slice.
 */
export function readSources(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: SourceListing,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Sources> {
  const asked = new URLSearchParams({
    grouping,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/sources?${asked}&${asking(window, population)}`,
    sourcesSchema,
    signal,
  );
}

/**
 * One slice of the addresses a single site sent a period's visitors from, busiest first.
 *
 * The site is named as the list of sites names it, and its visitors are counted on the same terms,
 * so the addresses inside a row add up to the row. The figures describing the whole describe the
 * one site: its visitors, how many addresses it had, and its busiest address.
 */
export function readSourceAddresses(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  site: string,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Sources> {
  const asked = new URLSearchParams({
    grouping: 'address',
    within: site,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/sources?${asked}&${asking(window, population)}`,
    sourcesSchema,
    signal,
  );
}

/**
 * Who the crawlers on a period's list of sources were: each by the name it gave and the company
 * that confirmed it, under the verdict it was given.
 *
 * Always about everybody, since a list kept to people has no row of crawlers to open.
 */
export function readSourceCrawlers(
  siteId: string,
  window: AnalyticsWindow,
  signal?: AbortSignal,
): Promise<SourceCrawlers> {
  return readResource(
    `${siteAddress(siteId)}/sources/crawlers?${period(window)}`,
    sourceCrawlersSchema,
    signal,
  );
}

/**
 * How a period's audience divides between kinds of device.
 *
 * Nothing to page through: the kinds are a closed set of five, so the whole answer arrives at
 * once and the rows add up to the total beside them.
 */
export function readDevices(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  signal?: AbortSignal,
): Promise<Devices> {
  return readResource(
    `${siteAddress(siteId)}/devices?${asking(window, population)}`,
    devicesSchema,
    signal,
  );
}

/**
 * One slice of the browsers or operating systems a period's audience used, commonest first.
 *
 * Read exactly like the page and place lists, including the figures that describe the whole
 * period rather than the slice.
 */
export function readSoftware(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: SoftwareGrouping,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Software> {
  const asked = new URLSearchParams({
    grouping,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/software?${asked}&${asking(window, population)}`,
    softwareSchema,
    signal,
  );
}

/**
 * One slice of what a period's visitors operated, most pressed first.
 *
 * Read exactly like the page, place and software lists, including the figures that describe the
 * whole period rather than the slice.
 */
export function readActions(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: ActionGrouping,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<Actions> {
  const asked = new URLSearchParams({
    grouping,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/actions?${asked}&${asking(window, population)}`,
    actionsSchema,
    signal,
  );
}

/** What is needed to start measuring another website. */
export interface NewSite {
  readonly domain: string;
  readonly timeZoneId: string;
}

/** Starts measuring another website, owned by whoever added it. */
export function addSite(site: NewSite, proof: string): Promise<Site> {
  return submitResource(SITES, 'POST', proof, siteSchema, site);
}

/**
 * Stops measuring a website, and takes everything measured for it with them.
 *
 * Answered with nothing at all, so it goes through the call that expects no body: reading an
 * empty answer as an object would fail on the very answer that means it worked.
 */
export function removeSite(siteId: string, proof: string): Promise<void> {
  return discardResource(siteAddress(siteId), 'DELETE', proof);
}

/** Everything about one website that its owner decides. */
export function readSiteSettings(siteId: string, signal?: AbortSignal): Promise<SiteSettings> {
  return readResource(`${siteAddress(siteId)}/settings`, siteSettingsSchema, signal);
}

/**
 * What a change to a website's settings can name.
 *
 * The answer gives a website with no sitemap a null address, and the question must not: null means
 * unchanged on the way in, as for every other setting, and an empty address is what removes one.
 */
export type SiteSettingsChange = Partial<Omit<SiteSettings, 'sitemapAddress'>> & {
  readonly sitemapAddress?: string;
};

/**
 * Changes one website's settings.
 *
 * A setting left out is left as it was, so this sends only what is being changed.
 */
export function updateSiteSettings(
  siteId: string,
  settings: SiteSettingsChange,
  proof: string,
): Promise<SiteSettings> {
  return submitResource(
    `${siteAddress(siteId)}/settings`,
    'PUT',
    proof,
    siteSettingsSchema,
    settings,
  );
}

/**
 * How reading a website's sitemap is going.
 *
 * Asked apart from the settings because it moves on its own: nothing about the website changes while
 * its pages are being read, and the screen watching them has no reason to ask for the rest again.
 */
export function readSitemapStatus(siteId: string, signal?: AbortSignal): Promise<SitemapStatus> {
  return readResource(`${siteAddress(siteId)}/sitemap`, sitemapStatusSchema, signal);
}

/**
 * How a period's pages were actually read.
 *
 * One answer about one period rather than a list, and it carries how much of the period it could
 * be taken from alongside what it found.
 */
export function readEngagement(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  signal?: AbortSignal,
): Promise<Engagement> {
  return readResource(
    `${siteAddress(siteId)}/engagement?${asking(window, population)}`,
    engagementSchema,
    signal,
  );
}

/**
 * One slice of a period's pages ranked by how they were read, rather than by how often.
 *
 * Read exactly like the page, place and software lists, including the figures that describe the
 * whole period rather than the slice.
 */
export function readPageEngagement(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  ranking: EngagementRanking,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<PageEngagement> {
  const asked = new URLSearchParams({
    ranking,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/engagement/pages?${asked}&${asking(window, population)}`,
    pageEngagementSchema,
    signal,
  );
}

/** Judged visits over a period, grouped by what generated them. */
export function readTraffic(
  siteId: string,
  window: AnalyticsWindow,
  signal?: AbortSignal,
): Promise<Traffic> {
  return readResource(`${siteAddress(siteId)}/traffic?${period(window)}`, trafficSchema, signal);
}

/**
 * What generated a website's traffic, counted in buckets across a period.
 *
 * The same visits the breakdown reports, cut a second way: the breakdown answers what a period
 * held altogether and this answers how that changed as the period went along.
 */
export function readTrafficSeries(
  siteId: string,
  window: AnalyticsWindow,
  granularity: Granularity,
  signal?: AbortSignal,
): Promise<TrafficSeries> {
  const asked = new URLSearchParams({ granularity });

  return readResource(
    `${siteAddress(siteId)}/traffic/series?${asked}&${period(window)}`,
    trafficSeriesSchema,
    signal,
  );
}

/**
 * The AI crawlers a period's judged visits came from: by the company that confirmed each, and apart
 * from every company, the names used by visits nothing confirmed.
 */
export function readAiCrawlers(
  siteId: string,
  window: AnalyticsWindow,
  signal?: AbortSignal,
): Promise<AiCrawlers> {
  return readResource(
    `${siteAddress(siteId)}/traffic/ai-crawlers?${period(window)}`,
    aiCrawlersSchema,
    signal,
  );
}

/**
 * The most recent judged visits over a period, with the evidence behind each verdict.
 *
 * How many to bring back is decided by the screen rather than left to the engine's own default,
 * because it is the screen that knows how many rows a reader will actually work through.
 *
 * What the reader narrowed to is asked of the engine rather than applied to what comes back. A
 * screen that filtered a page of rows would be filtering a slice of the period, so the figures
 * beside the list would describe a different list from the one on it.
 */
export function readVisits(
  siteId: string,
  window: AnalyticsWindow,
  limit: number,
  offset: number,
  filters: JourneyFilters = EVERY_JOURNEY,
  signal?: AbortSignal,
): Promise<Visits> {
  const asked = narrowingParams(filters);

  asked.set('limit', String(limit));
  asked.set('offset', String(offset));

  return readResource(
    `${siteAddress(siteId)}/visits?${asked}&${period(window)}`,
    visitsSchema,
    signal,
  );
}

/**
 * What a period's judged visits held, so the controls that narrow the list offer only real values.
 *
 * Asked of the whole period rather than of whatever is left after the rest of the narrowing. A set
 * of options that changed shape with every press would cost a fresh reading of the period each
 * time, and the figure beside a value would be describing a list nobody had asked for yet.
 */
export function readFacets(
  siteId: string,
  window: AnalyticsWindow,
  signal?: AbortSignal,
): Promise<VisitFacets> {
  return readResource(
    `${siteAddress(siteId)}/visits/facets?${period(window)}`,
    visitFacetsSchema,
    signal,
  );
}

/**
 * How a period's visits went: how many there were, and how many were a single page.
 *
 * Counted from activity rather than from what the engine has judged, so it keeps step with the
 * headline totals instead of trailing them.
 */
export function readVisitTotals(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  signal?: AbortSignal,
): Promise<VisitTotals> {
  return readResource(
    `${siteAddress(siteId)}/visits/totals?${asking(window, population)}`,
    visitTotalsSchema,
    signal,
  );
}

/**
 * One slice of the pages a period's visits began or ended on, commonest first.
 *
 * Read exactly like the other lists, including the figures that describe the whole period rather
 * than the slice.
 */
export function readVisitPages(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  position: VisitPosition,
  limit: number,
  offset: number,
  signal?: AbortSignal,
): Promise<VisitPages> {
  const asked = new URLSearchParams({
    position,
    limit: String(limit),
    offset: String(offset),
  });

  return readResource(
    `${siteAddress(siteId)}/visits/pages?${asked}&${asking(window, population)}`,
    visitPagesSchema,
    signal,
  );
}

/**
 * The pages one visit went through, in order.
 *
 * No period: a visit's identity already says when it began, and this is the whole of one visit
 * rather than a slice of a period.
 */
export function readVisitJourney(
  siteId: string,
  visit: string,
  signal?: AbortSignal,
): Promise<VisitJourney> {
  return readResource(
    `${siteAddress(siteId)}/visits/${encodeURIComponent(visit)}/journey`,
    visitJourneySchema,
    signal,
  );
}

/**
 * What is happening on a website in the last half hour.
 *
 * The only question in this file that carries no period. What "now" is and how far back it reaches
 * belong to the engine, so there is nothing about the present moment for a screen to name — which
 * is what lets a screen that renews itself ask the very same question every time.
 */
export function readLive(siteId: string, signal?: AbortSignal): Promise<Live> {
  return readResource(`${siteAddress(siteId)}/live`, liveSchema, signal);
}

/**
 * What one visitor who is here has been doing, in order.
 *
 * Asked over the minutes of the reading it sits under, named by that reading's instant, so the
 * pages counted on the row and the pages listed under it are one reading of one window even when
 * a beat has passed between them.
 *
 * @param at When the reading the row was drawn from was taken.
 */
export function readLiveTrail(
  siteId: string,
  visitor: string,
  at: string,
  signal?: AbortSignal,
): Promise<LiveTrail> {
  const asked = new URLSearchParams({ at });

  return readResource(
    `${siteAddress(siteId)}/live/${encodeURIComponent(visitor)}/trail?${asked}`,
    liveTrailSchema,
    signal,
  );
}

/** The keys a website's own server may report with. */
export function listServerKeys(siteId: string, signal?: AbortSignal): Promise<ServerKey[]> {
  return readResource(serverKeysAddress(siteId), serverKeysSchema, signal);
}

export function createServerKey(
  siteId: string,
  name: string,
  proof: string,
): Promise<IssuedServerKey> {
  return submitResource(serverKeysAddress(siteId), 'POST', proof, issuedServerKeySchema, { name });
}

export function revokeServerKey(siteId: string, keyId: string, proof: string): Promise<void> {
  return discardResource(
    `${serverKeysAddress(siteId)}/${encodeURIComponent(keyId)}`,
    'DELETE',
    proof,
  );
}

function serverKeysAddress(siteId: string): string {
  return `${siteAddress(siteId)}/server-keys`;
}

function siteAddress(siteId: string): string {
  return `${SITES}/${encodeURIComponent(siteId)}`;
}

function period(window: AnalyticsWindow): URLSearchParams {
  return new URLSearchParams({ from: window.from, to: window.to });
}

/**
 * The period a question is about and the population it is asked of.
 *
 * Every question about activity carries both, so the totals, the graph and every list on a screen
 * kept to people are answers about the same people. The questions about verdicts carry the period
 * alone: a verdict already says who a visit was.
 */
function asking(window: AnalyticsWindow, population: Population): URLSearchParams {
  return withPopulation(period(window), population);
}

/** The account the caller belongs to, everybody in it, and everybody who has been asked to join. */
export function describeOrganization(signal?: AbortSignal): Promise<Organization> {
  return readResource(ORGANIZATION, organizationSchema, signal);
}

export function renameOrganization(name: string, proof: string): Promise<void> {
  return discardResource(ORGANIZATION, 'PATCH', proof, { name });
}

/** What somebody is being asked to do in the account. */
export interface Standing {
  readonly userId: string;
  readonly role: OrganizationRole;
}

export function changeStanding(standing: Standing, proof: string): Promise<void> {
  return discardResource(`${ORGANIZATION}/people/${standing.userId}`, 'PATCH', proof, {
    role: standing.role,
  });
}

export function removePerson(userId: string, proof: string): Promise<void> {
  return discardResource(`${ORGANIZATION}/people/${userId}`, 'DELETE', proof);
}

/** Who is being asked to join, and as what. */
export interface Invitation {
  readonly emailAddress: string;
  readonly role: OrganizationRole;
}

/**
 * Asks somebody to join.
 *
 * The engine answers with nothing and the list is read again afterwards, so that what a screen
 * shows is always the account as the engine holds it rather than one row assembled here.
 */
export function invitePerson(invitation: Invitation, proof: string): Promise<void> {
  return discardResource(`${ORGANIZATION}/invitations`, 'POST', proof, invitation);
}

export function revokeInvitation(invitationId: string, proof: string): Promise<void> {
  return discardResource(`${ORGANIZATION}/invitations/${invitationId}`, 'DELETE', proof);
}

/**
 * Closes the account the caller runs.
 *
 * Answered with the session as it now stands, because closing an account changes what the person
 * who did it is allowed to see, and the screen they land on is decided from that answer.
 */
export function closeAccount(proof: string): Promise<Session> {
  return submitResource(CLOSURE, 'POST', proof, sessionSchema);
}

/** Brings a closed account back, with everything as it was. Answered the same way. */
export function restoreAccount(proof: string): Promise<Session> {
  return submitResource(CLOSURE, 'DELETE', proof, sessionSchema);
}

/** Changes the name the caller is shown under. */
export function renameAccount(displayName: string, proof: string): Promise<SignedInUser> {
  return submitResource(ACCOUNT, 'PATCH', proof, signedInUserSchema, { displayName });
}

/** A password being replaced. */
export interface PasswordChange {
  readonly currentPassword: string;
  readonly newPassword: string;
}

export function changePassword(change: PasswordChange, proof: string): Promise<void> {
  return discardResource(`${ACCOUNT}/password`, 'PUT', proof, change);
}

/**
 * Reads what an invitation is for.
 *
 * The secret travels in the body rather than in the address, because what is in an address is
 * written to access logs, kept in browser history and passed on in a referrer header — and this
 * one is a way into an account for as long as it lasts.
 */
export function previewInvitation(token: string, proof: string): Promise<InvitationPreview> {
  return submitResource(`${INVITATIONS}/preview`, 'POST', proof, invitationPreviewSchema, {
    token,
  });
}

/** Everything the join screen collects, which is nothing at all where an account already exists. */
export interface Acceptance {
  readonly token: string;
  readonly displayName: string | null;
  readonly password: string | null;
}

export function acceptInvitation(acceptance: Acceptance, proof: string): Promise<Join> {
  return submitResource(`${INVITATIONS}/accept`, 'POST', proof, joinSchema, acceptance);
}
