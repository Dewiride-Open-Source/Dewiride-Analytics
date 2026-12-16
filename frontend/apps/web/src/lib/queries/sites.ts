'use client';

import {
  keepPreviousData,
  type QueryClient,
  queryOptions,
  skipToken,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { useCallback } from 'react';
import { EVERY_JOURNEY, type JourneyFilters } from '@/lib/analytics/journeys';
import type { Population } from '@/lib/analytics/people-only';
import type {
  AllTimeGranularity,
  AnalyticsWindow,
  Granularity,
  PeriodGranularity,
} from '@/lib/analytics/period';
import type { PagesListing, PostsListing } from '@/lib/analytics/posts';
import type { NewSite } from '@/lib/api/endpoints';
import {
  addSite,
  listSites,
  readActions,
  readAiCrawlers,
  readAllPages,
  readAllTime,
  readAllTimeSeries,
  readAllTimeTraffic,
  readDevices,
  readEngagement,
  readFacets,
  readInsights,
  readInsightsPosts,
  readLive,
  readLiveTrail,
  readLocations,
  readOverview,
  readPageEngagement,
  readPages,
  readPostInsights,
  readPostSeries,
  readPostsPage,
  readSeries,
  readSoftware,
  readSourceAddresses,
  readSourceCrawlers,
  readSources,
  readTraffic,
  readTrafficSeries,
  readVisitJourney,
  readVisitPages,
  readVisits,
  readVisitTotals,
} from '@/lib/api/endpoints';
import type {
  ActionGrouping,
  EngagementRanking,
  LocationGrouping,
  SeriesMetric,
  Session,
  Site,
  SitemapStatus,
  SoftwareGrouping,
  SourceListing,
  VisitPosition,
} from '@/lib/api/schemas';
import {
  actionsKey,
  aiCrawlersKey,
  allPagesKey,
  allTimeKey,
  allTimeSeriesKey,
  allTimeTrafficKey,
  devicesKey,
  engagementKey,
  facetsKey,
  insightsKey,
  insightsPostsKey,
  liveKey,
  liveTrailKey,
  locationsKey,
  overviewKey,
  type PostsReadingStage,
  pageEngagementKey,
  pagesKey,
  postInsightsKey,
  postSeriesKey,
  postsPageKey,
  seriesKey,
  sitesKey,
  softwareKey,
  sourceAddressesKey,
  sourceCrawlersKey,
  sourcesKey,
  trafficKey,
  trafficSeriesKey,
  visitJourneyKey,
  visitPagesKey,
  visitsKey,
  visitTotalsKey,
} from './keys';
import { sessionKey } from './session';

/** How long an answer about traffic is treated as current before it is asked again. */
const FRESH_FOR = 30_000;

/** The same, for answers that only change as visits finish. */
const JUDGED_FRESH_FOR = 120_000;

/**
 * The same, for answers across all time.
 *
 * A minute. Most of all time is months already counted, and only the running month moves; a total
 * of years moves by a reader's visit far less than a week's does.
 */
const ALL_TIME_FRESH_FOR = 60_000;

/**
 * How often a screen about the present moment asks again.
 *
 * Ten seconds. Slower and somebody watching their site being swept sees it in stills; faster and
 * the reading costs more than it tells anybody, since a visitor counts towards the answer for a
 * full half hour and almost nothing in it can change from one second to the next.
 */
const LIVE_EVERY = 10_000;

/**
 * The websites the signed-in person is allowed to look at.
 *
 * Asked for only once somebody is signed in. The bar across the top is on every screen, including
 * the two nobody is signed in on, and asking there would be a refusal on every first visit.
 *
 * @param enabled Whether to ask at all.
 */
export function useSites(enabled = true) {
  return useQuery({
    queryKey: sitesKey,
    queryFn: ({ signal }) => listSites(signal),
    enabled,
    staleTime: 60_000,
  });
}

/**
 * Headline totals for one website over a period, for one population.
 *
 * @param enabled Whether to ask at all.
 */
export function useOverview(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  enabled = true,
) {
  return useQuery({ ...overviewQuery(siteId, window, population), enabled });
}

/**
 * Asks ahead for headline totals for one website over a window, for one population, so the
 * figures a choice somebody is reaching for will need are waiting by the time it is made. An answer
 * already held and still current is not asked for again.
 */
export function usePrefetchOverview() {
  const cache = useQueryClient();

  return useCallback(
    (siteId: string, window: AnalyticsWindow, population: Population) => {
      void cache.prefetchQuery(overviewQuery(siteId, window, population));
    },
    [cache],
  );
}

/** How headline totals are asked for and kept, whether they are asked for now or ahead. */
function overviewQuery(siteId: string, window: AnalyticsWindow, population: Population) {
  return queryOptions({
    queryKey: overviewKey(siteId, window, population),
    queryFn: ({ signal }) => readOverview(siteId, window, population, signal),
    staleTime: FRESH_FOR,
  });
}

/**
 * One measure for one website, counted in buckets of the given size across a period.
 *
 * Asked only while it is being drawn. The picture on the overview answers two questions and shows
 * one at a time, and a screen that opens on the other has no reason to read this.
 *
 * @param enabled Whether to ask at all.
 */
export function useSeries(
  siteId: string,
  metric: SeriesMetric,
  window: AnalyticsWindow,
  population: Population,
  granularity: Granularity,
  enabled = true,
) {
  return useQuery({
    queryKey: seriesKey(siteId, metric, window, population, granularity),
    queryFn: ({ signal }) => readSeries(siteId, metric, window, population, granularity, signal),
    enabled,
    staleTime: FRESH_FOR,
  });
}

/**
 * A website's totals across its whole record, for one population.
 *
 * Asked under all time; on the overview, on a shorter period wherever the ways of cutting its
 * picture are listed, since where the record begins says whether its years can be offered from
 * there; and on any period once somebody reaches for the period — on the overview because its
 * chooser decides its offer of all time on it and all time chosen next is drawn from it, and on
 * User journey so that the list under all time chosen next finds it waiting. Under everybody it is
 * the same question all time's cards ask, filed under the same name, so every one of those places
 * shares one answer.
 *
 * The zone is asked about by name only: the engine answers in the zone it holds for the website, and
 * the name keeps an answer from one zone from being read in another.
 *
 * @param enabled Whether to ask at all.
 */
export function useAllTime(
  siteId: string,
  timeZoneId: string,
  population: Population,
  enabled = true,
) {
  return useQuery({
    queryKey: allTimeKey(siteId, timeZoneId, population),
    queryFn: ({ signal }) => readAllTime(siteId, population, signal),
    enabled,
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * What a website's whole record says, for one population.
 *
 * Under everybody it is the same question the screen checks a population against, filed under the
 * same name, so that check costs nothing. Nothing is asked until the website is known, which lets the
 * screen about the record be the same screen before it is known and after.
 *
 * @param site The website, or nothing while which one it is has still to be read.
 */
export function useInsights(
  site: Pick<Site, 'id' | 'timeZoneId'> | undefined,
  population: Population,
) {
  return useQuery({
    queryKey: insightsKey(site?.id, site?.timeZoneId, population),
    queryFn:
      site === undefined ? skipToken : ({ signal }) => readInsights(site.id, population, signal),
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * A website's posts as its whole record reads them, for one population.
 *
 * Asked only once its sitemap is known to list some: a website with none has nothing to ask about,
 * and the screen says why from how reading its sitemap stands. Each reading that finishes is asked
 * about afresh, and again once every page it lists has been read, and the lists already on the
 * screen stay there until the answer lands, so a sitemap read again while somebody is looking does
 * not empty the lists under them. Only the same lists are kept like that: an answer about other
 * people, another zone or another website is never shown in the meantime.
 *
 * @param site The website.
 * @param population Whose views are counted.
 * @param reading How reading its sitemap stands, or nothing while that is still being asked.
 */
export function useInsightsPosts(
  site: Pick<Site, 'id' | 'timeZoneId'>,
  population: Population,
  reading: SitemapStatus | undefined,
) {
  const key = insightsPostsKey(site.id, site.timeZoneId, population, stageOf(reading));

  return useQuery({
    queryKey: key,
    queryFn: listsPosts(reading)
      ? ({ signal }) => readInsightsPosts(site.id, population, signal)
      : skipToken,
    // Everything in the name but how far reading had got: the same lists, as of an earlier stage.
    placeholderData: (previous, previousQuery) =>
      previousQuery !== undefined && namedAlike(key, previousQuery.queryKey, key.length - 1)
        ? previous
        : undefined,
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * How many parts at the start of the name of a page of a website's posts say which list it is a page
 * of: the website, its zone and the population.
 */
const POSTS_LIST_NAMED_BY = 5;

/**
 * One page of a website's posts, for one population, searched, ordered and paged as asked.
 *
 * Asked only once its sitemap is known to list some, for the reason the posts on Insights are, and
 * afresh as each reading finishes and again once every page it lists has been read. While another
 * page of the same list is on its way — another page, another order, another search, or the same one
 * as of a later reading — the page already on the screen stays there until the answer lands. Only a
 * page of the same list is kept like that: a page about other people, another zone or another
 * website is never shown in the meantime.
 *
 * @param site The website.
 * @param population Whose views are counted.
 * @param listing The page, and what it is a page of.
 * @param reading How reading its sitemap stands, or nothing while that is still being asked.
 */
export function usePostsPage(
  site: Pick<Site, 'id' | 'timeZoneId'>,
  population: Population,
  listing: PostsListing,
  reading: SitemapStatus | undefined,
) {
  const key = postsPageKey(site.id, site.timeZoneId, population, listing, stageOf(reading));

  return useQuery({
    queryKey: key,
    queryFn: listsPosts(reading)
      ? ({ signal }) => readPostsPage(site.id, population, listing, signal)
      : skipToken,
    placeholderData: (previous, previousQuery) =>
      previousQuery !== undefined && namedAlike(key, previousQuery.queryKey, POSTS_LIST_NAMED_BY)
        ? previous
        : undefined,
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * How many parts at the start of the name of a page of a website's pages say which list it is a page
 * of: the website, its zone and the population.
 */
const PAGES_LIST_NAMED_BY = 6;

/**
 * One page of the list of every page of a website, for one population, searched and paged as asked.
 *
 * Read from the record alone, with nothing asked about the sitemap. While another page of the same
 * list is on its way — another page, another search, or another size of page — the page already on
 * the screen stays there until the answer lands. Only a page of the same list is kept like that: a
 * page about other people, another zone or another website is never shown in the meantime.
 *
 * @param site The website.
 * @param population Whose views are counted.
 * @param listing The page, and what it is a page of.
 */
export function useAllPages(
  site: Pick<Site, 'id' | 'timeZoneId'>,
  population: Population,
  listing: PagesListing,
) {
  const key = allPagesKey(site.id, site.timeZoneId, population, listing);

  return useQuery({
    queryKey: key,
    queryFn: ({ signal }) => readAllPages(site.id, population, listing, signal),
    placeholderData: (previous, previousQuery) =>
      previousQuery !== undefined && namedAlike(key, previousQuery.queryKey, PAGES_LIST_NAMED_BY)
        ? previous
        : undefined,
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * How far reading a website's sitemap has got, as far as its posts are concerned.
 *
 * @param reading How reading it stands, or nothing while that is still being asked.
 */
function stageOf(reading: SitemapStatus | undefined): PostsReadingStage {
  return { readAt: reading?.readAt ?? null, pagesRead: (reading?.reading ?? 0) === 0 };
}

/**
 * Whether a reading of a website's sitemap lists any posts to ask about.
 *
 * @param reading How reading it stands, or nothing while that is still being asked.
 */
function listsPosts(reading: SitemapStatus | undefined): boolean {
  return reading !== undefined && reading.posts > 0;
}

/**
 * Whether two names of cached answers are as long as each other and begin with the same parts.
 *
 * @param key One name.
 * @param earlier The other.
 * @param parts How many parts at the start of them have to be the same.
 */
function namedAlike(key: readonly unknown[], earlier: readonly unknown[], parts: number): boolean {
  return (
    key.length === earlier.length && key.slice(0, parts).every((part, at) => part === earlier[at])
  );
}

/**
 * One post's whole record, for one population.
 *
 * Nothing is asked until both the website and the post are known, which lets the screen about the
 * post be the same screen before either is known and after. Under everybody it is the same question
 * the screen checks a population against, filed under the same name, so that check costs nothing.
 *
 * @param site The website, or nothing while which one it is has still to be read.
 * @param path The post the screen's address names, or nothing where it names none.
 * @param population Whose views are counted.
 * @param enabled Whether to ask at all.
 */
export function usePostInsights(
  site: Pick<Site, 'id' | 'timeZoneId'> | undefined,
  path: string | null,
  population: Population,
  enabled = true,
) {
  return useQuery({
    queryKey: postInsightsKey(site?.id, site?.timeZoneId, path, population),
    queryFn:
      site === undefined || path === null || !enabled
        ? skipToken
        : ({ signal }) => readPostInsights(site.id, path, population, signal),
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * One post's views across a period, counted in buckets of the given size, for one population.
 *
 * Asked only while it is drawn: all time's picture of a post is drawn from the months of its record,
 * which the screen already holds.
 *
 * @param enabled Whether to ask at all.
 */
export function usePostSeries(
  siteId: string,
  path: string,
  window: AnalyticsWindow,
  population: Population,
  granularity: PeriodGranularity,
  enabled = true,
) {
  return useQuery({
    queryKey: postSeriesKey(siteId, path, window, population, granularity),
    queryFn: ({ signal }) => readPostSeries(siteId, path, window, population, granularity, signal),
    enabled,
    staleTime: FRESH_FOR,
  });
}

/**
 * One measure across all time, month by month or year by year, asked only while it is drawn.
 *
 * @param enabled Whether to ask at all.
 */
export function useAllTimeSeries(
  siteId: string,
  timeZoneId: string,
  metric: SeriesMetric,
  granularity: AllTimeGranularity,
  population: Population,
  enabled = true,
) {
  return useQuery({
    queryKey: allTimeSeriesKey(siteId, timeZoneId, metric, granularity, population),
    queryFn: ({ signal }) => readAllTimeSeries(siteId, metric, granularity, population, signal),
    enabled,
    staleTime: ALL_TIME_FRESH_FOR,
  });
}

/**
 * What generated a website's traffic across all time, asked only while it is drawn, and held current
 * for as long as any answer counted from verdicts.
 *
 * @param enabled Whether to ask at all.
 */
export function useAllTimeTraffic(
  siteId: string,
  timeZoneId: string,
  granularity: AllTimeGranularity,
  enabled = true,
) {
  return useQuery({
    queryKey: allTimeTrafficKey(siteId, timeZoneId, granularity),
    queryFn: ({ signal }) => readAllTimeTraffic(siteId, granularity, signal),
    enabled,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * One slice of the pages on a website over a period.
 *
 * The slice already fetched stays on screen while the next one is being read, so moving through
 * the list slides from one set of rows to the next instead of collapsing the list to a blank box
 * and pushing everything below it up the screen.
 */
export function usePages(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  limit: number,
  offset: number,
) {
  return useQuery({
    queryKey: pagesKey(siteId, window, population, limit, offset),
    queryFn: ({ signal }) => readPages(siteId, window, population, limit, offset, signal),
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of the places a period's audience was in.
 *
 * Kept on screen while the next slice is read, and while the reader switches between countries
 * and towns, so neither move collapses the card and shoves everything below it up the page.
 */
export function useLocations(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: LocationGrouping,
  limit: number,
  offset: number,
) {
  return useQuery({
    queryKey: locationsKey(siteId, window, population, grouping, limit, offset),
    queryFn: ({ signal }) =>
      readLocations(siteId, window, population, grouping, limit, offset, signal),
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of where a period's visitors came from.
 *
 * Kept on screen while the next slice is read, and while the reader switches between the overall
 * shape and the sending sites, so neither move collapses the card and shoves everything below it
 * up the page.
 */
export function useSources(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: SourceListing,
  limit: number,
  offset: number,
) {
  return useQuery({
    queryKey: sourcesKey(siteId, window, population, grouping, limit, offset),
    queryFn: ({ signal }) =>
      readSources(siteId, window, population, grouping, limit, offset, signal),
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of the addresses a single site sent a period's visitors from.
 *
 * Asked for only once somebody opens the site, since most rows are never opened. Kept on screen
 * while the next slice is read, on the same terms as the list it opened from.
 */
export function useSourceAddresses(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  site: string,
  limit: number,
  offset: number,
) {
  return useQuery({
    queryKey: sourceAddressesKey(siteId, window, population, site, limit, offset),
    queryFn: ({ signal }) =>
      readSourceAddresses(siteId, window, population, site, limit, offset, signal),
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * Who the crawlers on a period's list of sources were.
 *
 * Asked for only once somebody opens the row of crawlers, and held current for as long as answers
 * that only change as visits finish, since every row of it rests on a verdict.
 */
export function useSourceCrawlers(siteId: string, window: AnalyticsWindow) {
  return useQuery({
    queryKey: sourceCrawlersKey(siteId, window),
    queryFn: ({ signal }) => readSourceCrawlers(siteId, window, signal),
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * How a period's audience divides between kinds of device.
 *
 * Always asked, whichever way the card is being read: it carries the total the card states, and
 * the two lists beside it are answers about the same audience.
 */
export function useDevices(siteId: string, window: AnalyticsWindow, population: Population) {
  return useQuery({
    queryKey: devicesKey(siteId, window, population),
    queryFn: ({ signal }) => readDevices(siteId, window, population, signal),
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of the software a period's audience used.
 *
 * Asked only while it is being looked at — a card opened on the device split has no reason to
 * fetch a browser list nobody has asked for — and kept on screen while the next slice is read.
 */
export function useSoftware(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: SoftwareGrouping,
  limit: number,
  offset: number,
  enabled: boolean,
) {
  return useQuery({
    queryKey: softwareKey(siteId, window, population, grouping, limit, offset),
    queryFn: ({ signal }) =>
      readSoftware(siteId, window, population, grouping, limit, offset, signal),
    enabled,
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * Starts measuring another website.
 *
 * The list of websites is asked for again rather than patched, because what somebody may see is
 * the engine's answer rather than this screen's arithmetic. Exactly the list and nothing under it:
 * asking by prefix would match every question already answered about every other website and send
 * the lot round again, none of which a website being added can have changed.
 */
export function useAddSite() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: (site: NewSite) => addSite(site, proofFrom(cache)),
    onSuccess: () => {
      void cache.invalidateQueries({ queryKey: sitesKey, exact: true });
    },
  });
}

/**
 * The proof-of-origin value the engine last issued.
 *
 * Read at the moment of use rather than held, because it belongs to the identity it was issued to
 * and a fresh one arrives with every answer that changes who is signed in.
 */
function proofFrom(cache: QueryClient): string {
  const proof = cache.getQueryData<Session>(sessionKey)?.token;

  if (!proof) {
    throw new Error('No session has been read yet, so nothing can be submitted.');
  }

  return proof;
}

/**
 * One slice of what a period's visitors operated, most pressed first.
 *
 * Asked only while it is being looked at, and kept on screen while the next slice is read.
 */
export function useActions(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  grouping: ActionGrouping,
  limit: number,
  offset: number,
  enabled: boolean,
) {
  return useQuery({
    queryKey: actionsKey(siteId, window, population, grouping, limit, offset),
    queryFn: ({ signal }) =>
      readActions(siteId, window, population, grouping, limit, offset, signal),
    enabled,
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * Judged visits over a period, grouped by what generated them.
 *
 * Held current for longer than the headline totals. A visit is not judged until it has finished,
 * so this answer moves at the pace visits end rather than at the pace pages are read, and asking
 * again every half minute would be asking the same question repeatedly.
 *
 * @param enabled Whether to ask at all. A screen that only needs the answer while it is kept to
 * people has no reason to pay for it the rest of the time.
 */
export function useTraffic(siteId: string, window: AnalyticsWindow, enabled = true) {
  return useQuery({
    queryKey: trafficKey(siteId, window),
    queryFn: ({ signal }) => readTraffic(siteId, window, signal),
    enabled,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * What generated a period's traffic, bucket by bucket.
 *
 * Held current for as long as the breakdown it agrees with, and asked only while it is being
 * drawn. Both count visits that have finished, so both move at the pace visits end.
 *
 * @param enabled Whether to ask at all.
 */
export function useTrafficSeries(
  siteId: string,
  window: AnalyticsWindow,
  granularity: Granularity,
  enabled = true,
) {
  return useQuery({
    queryKey: trafficSeriesKey(siteId, window, granularity),
    queryFn: ({ signal }) => readTrafficSeries(siteId, window, granularity, signal),
    enabled,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * The AI crawlers a period's judged visits came from, by the company that confirmed each.
 *
 * Held current for as long as the breakdown, whose two kinds of AI crawler it divides up.
 *
 * @param enabled Whether to ask at all. A screen kept to people has nothing to ask it for.
 */
export function useAiCrawlers(siteId: string, window: AnalyticsWindow, enabled = true) {
  return useQuery({
    queryKey: aiCrawlersKey(siteId, window),
    queryFn: ({ signal }) => readAiCrawlers(siteId, window, signal),
    enabled,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * One slice of a website's judged visits, newest first, with the evidence behind each verdict.
 *
 * The slice on screen is kept while the next is read, so moving through the list does not empty
 * the card and drop everything below it up the page between one slice and the next — and the same
 * while a reader narrows the list, which is otherwise the moment the screen collapses under the
 * controls they are still using.
 */
export function useVisits(
  siteId: string,
  window: AnalyticsWindow,
  limit: number,
  offset: number,
  filters: JourneyFilters = EVERY_JOURNEY,
) {
  return useQuery({
    queryKey: visitsKey(siteId, window, limit, offset, filters),
    queryFn: ({ signal }) => readVisits(siteId, window, limit, offset, filters, signal),
    placeholderData: keepPreviousData,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * What this period's judged visits held, for the controls that narrow the list.
 *
 * Only asked once somebody reaches for those controls. Working out what a period held means going
 * back over the period's whole activity, which is worth doing for a reader who is about to narrow
 * the list and worth nothing at all on a screen they are only glancing at.
 *
 * The last answer is kept while a new one is read, so the values on offer do not empty themselves
 * under somebody's hand when the period changes beneath them.
 */
export function useFacets(siteId: string, window: AnalyticsWindow, wanted: boolean) {
  return useQuery({
    queryKey: facetsKey(siteId, window),
    queryFn: ({ signal }) => readFacets(siteId, window, signal),
    enabled: wanted,
    placeholderData: keepPreviousData,
    staleTime: JUDGED_FRESH_FOR,
  });
}

/**
 * How a period's pages were actually read.
 *
 * Always asked, whichever way the card is being read: it carries the coverage the card states,
 * and the list beside it is an answer about the same readings.
 */
export function useEngagement(siteId: string, window: AnalyticsWindow, population: Population) {
  return useQuery({
    queryKey: engagementKey(siteId, window, population),
    queryFn: ({ signal }) => readEngagement(siteId, window, population, signal),
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of a period's pages ranked by how they were read.
 *
 * Asked only while it is being looked at, and kept on screen while the next slice is read.
 */
export function usePageEngagement(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  ranking: EngagementRanking,
  limit: number,
  offset: number,
  enabled: boolean,
) {
  return useQuery({
    queryKey: pageEngagementKey(siteId, window, population, ranking, limit, offset),
    queryFn: ({ signal }) =>
      readPageEngagement(siteId, window, population, ranking, limit, offset, signal),
    enabled,
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * How a period's visits went.
 *
 * Always asked, whichever way the card beside it is being read: it carries the total every share
 * on that card is taken against.
 */
export function useVisitTotals(siteId: string, window: AnalyticsWindow, population: Population) {
  return useQuery({
    queryKey: visitTotalsKey(siteId, window, population),
    queryFn: ({ signal }) => readVisitTotals(siteId, window, population, signal),
    staleTime: FRESH_FOR,
  });
}

/**
 * One slice of the pages a period's visits began or ended on.
 *
 * Kept on screen while the next slice is read, and while the reader switches between arrivals and
 * departures, so neither move collapses the card and shoves everything below it up the page.
 */
export function useVisitPages(
  siteId: string,
  window: AnalyticsWindow,
  population: Population,
  position: VisitPosition,
  limit: number,
  offset: number,
) {
  return useQuery({
    queryKey: visitPagesKey(siteId, window, population, position, limit, offset),
    queryFn: ({ signal }) =>
      readVisitPages(siteId, window, population, position, limit, offset, signal),
    placeholderData: keepPreviousData,
    staleTime: FRESH_FOR,
  });
}

/**
 * The pages one visit went through.
 *
 * Asked only once somebody opens the visit. A screenful of visits is twenty-five journeys nobody
 * has asked to see, and each of them is a separate question of the store. Once read it is kept for
 * good: a finished visit's journey cannot change.
 */
export function useVisitJourney(siteId: string, visit: string, enabled: boolean) {
  return useQuery({
    queryKey: visitJourneyKey(siteId, visit),
    queryFn: ({ signal }) => readVisitJourney(siteId, visit, signal),
    enabled,
    staleTime: Infinity,
  });
}

/**
 * Who is on a website at this moment, asked again for as long as somebody is watching.
 *
 * Never held as current, because an answer about now is out of date the instant it is given: a tab
 * come back to asks straight away rather than showing the moment it was left on. A tab nobody is
 * looking at asks nothing at all — the beat still falls and the question is skipped — so a screen
 * left open overnight costs a screen left open rather than a night of readings.
 *
 * Whatever arrived last stays on screen while the next is on its way, and stays there if the next
 * one never comes. A live screen that emptied itself the moment one reading was refused would spend
 * a flaky minute telling somebody their site was deserted.
 *
 * @param watching Whether to keep asking. Off while the reader has held the screen still.
 */
export function useLiveTraffic(siteId: string, watching: boolean) {
  return useQuery({
    queryKey: liveKey(siteId),
    queryFn: ({ signal }) => readLive(siteId, signal),
    staleTime: 0,
    refetchInterval: watching ? LIVE_EVERY : false,
    refetchOnWindowFocus: watching,
  });
}

/**
 * What one visitor who is here has been doing, from the moment somebody opens their row.
 *
 * Only an opened row asks anything, so the cost of this screen is what the reader is actually
 * looking at rather than one question per visitor on it.
 *
 * Asked on no beat of its own: the beat is the live reading's, and each reading's instant renames
 * the question. A row still here is asked about under every new reading, and a row whose visitor
 * has gone keeps the instant it was last seen in, so it is never asked again and its trail stays
 * exactly as it stood — a row somebody is part-way through reading must not empty itself
 * underneath them. The answer to the last instant stays on screen until the answer to the next one
 * lands, and an answer over a fixed instant cannot change, so one is never asked for twice while
 * its row is on screen. Answers to instants no row asks about any more are let go on the cache's
 * ordinary terms, since every beat would otherwise leave one more behind.
 *
 * @param at When the reading the row was drawn from was taken.
 * @param opened Whether the row has been opened. Nothing is asked for until it has.
 */
export function useLiveTrail(siteId: string, visitor: string, at: string, opened: boolean) {
  return useQuery({
    queryKey: liveTrailKey(siteId, visitor, at),
    queryFn: ({ signal }) => readLiveTrail(siteId, visitor, at, signal),
    enabled: opened,
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  });
}
