'use client';

import { Bot } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useCallback, useId, useMemo, useState } from 'react';
import {
  type Buckets,
  type Column,
  cutShortNote,
  FiguresTable,
  judgingNote,
  PictureNotes,
  quietIn,
  useFigure,
  useWritten,
} from '@/components/charts/cut-picture';
import { Keys } from '@/components/charts/keys';
import { Picture, Settling } from '@/components/charts/picture';
import { ListEmpty, ListWaiting, RankedRow } from '@/components/dashboard/ranked-list';
import { stackedOption } from '@/components/dashboard/who-chart';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { FailureNotice } from '@/components/ui/failure-notice';
import type { AnalyticsWindow } from '@/lib/analytics/period';
import { judgedNoneOf, stillJudgingFrom } from '@/lib/analytics/traffic-series';
import type {
  AiCompany,
  AiCrawlerVisits,
  Site,
  TrafficCategory,
  TrafficSeries,
} from '@/lib/api/schemas';
import type { ChartPalette } from '@/lib/charts/palette';
import { softened } from '@/lib/charts/ring';
import { useAiCrawlers, useTrafficSeries } from '@/lib/queries/sites';
import { readableZone } from '@/lib/time-zones';

/** How the card's picture is cut and written, which the screen above settles for every picture. */
export type AiPictureCut = Omit<Buckets, 'timeZoneId' | 'zone'>;

interface SiteAiCrawlersProps {
  readonly site: Site;
  /** The window every list counts over. */
  readonly window: AnalyticsWindow;
  /** How the picture of the visits over that window is cut. */
  readonly cut: AiPictureCut;
  /** Opens the way a website's own server reports the visits its tracking code never sees. */
  readonly onShowKeys: () => void;
}

/** No month is left out of a period's picture: every bucket of it was counted. */
const NONE: readonly string[] = Object.freeze([]);

/** The confirmed and the claimed, as the breakdown names them. */
const CONFIRMED: TrafficCategory = 'known-ai-crawler';
const CLAIMED: TrafficCategory = 'suspected-ai-crawler';

/** What each kind of AI crawler is for, as the card writes it. */
const PURPOSES: Readonly<Record<string, string>> = {
  'ai-training': 'aiTraining',
  'ai-assistant': 'aiAssistant',
  'ai-search': 'aiSearch',
};

/**
 * Which AI companies read a website over a period, and which names were used by AI crawlers that
 * nothing confirmed.
 *
 * Two lists on one card and never one list, because they answer different questions. A company is
 * named only beside visits it confirmed as its own crawlers'; a visit that merely used a crawler's
 * name is listed under that name, apart from every company, since a name is one line of text the
 * visitor wrote. Every share on the card is of all its AI crawler visits, so the two lists add up to
 * the whole the card states.
 *
 * Above them, the same visits over the period, confirmed and claimed stacked apart.
 */
export function SiteAiCrawlers({ site, window, cut, onShowKeys }: SiteAiCrawlersProps) {
  const t = useTranslations('dashboard.aiCrawlers');
  const crawlers = useAiCrawlers(site.id, window);

  if (crawlers.isError) {
    return <FailureNotice error={crawlers.error} />;
  }

  if (crawlers.isPending) {
    return <ListWaiting />;
  }

  const { companies, unconfirmed } = crawlers.data;
  const confirmedVisits = companies.reduce((sum, company) => sum + company.visits, 0);
  const visits = confirmedVisits + unconfirmed.visits;

  if (visits === 0) {
    return (
      <ListEmpty
        icon={Bot}
        title={t('empty.title')}
        body={t('empty.body', { site: site.domain })}
        action={
          <Button tone="secondary" size="sm" onClick={onShowKeys}>
            {t('empty.action')}
          </Button>
        }
      />
    );
  }

  // Every bar on the card is drawn against its busiest row, whichever list that row is in, so a
  // company and a name used in its place can be compared at a glance.
  const most = Math.max(
    ...companies.map((company) => company.visits),
    ...unconfirmed.names.map((name) => name.visits),
  );
  // Where a company opens, every name on the card keeps the room its arrow takes, so the names in
  // both lists start in one place.
  const besideOpeners = companies.some(opensToCrawlers);

  return (
    <Card className="flex flex-col gap-4 p-5 sm:p-6">
      <header className="flex flex-col gap-0.5">
        <h2 className="text-base font-semibold text-foreground">{t('title')}</h2>
        <p className="text-sm text-foreground-muted tabular-nums">
          {t('total', { count: visits })}
        </p>
      </header>

      <AiVisitsPicture site={site} window={window} cut={cut} />

      <div className="flex flex-col gap-2">
        <h3 className="text-sm font-semibold text-foreground">{t('confirmed.title')}</h3>
        {companies.length === 0 ? (
          <p className="text-sm text-foreground-muted">{t('confirmed.none')}</p>
        ) : (
          <ul className="flex flex-col gap-0.5">
            {companies.map((company) => (
              <CompanyRow
                key={company.name}
                company={company}
                visits={visits}
                most={most}
                besideOpeners={besideOpeners}
              />
            ))}
          </ul>
        )}
      </div>

      {unconfirmed.visits > 0 ? (
        <div className="flex flex-col gap-2">
          <div className="flex flex-col gap-0.5">
            <h3 className="text-sm font-semibold text-foreground">{t('claimed.title')}</h3>
            <p className="text-sm text-foreground-muted">{t('claimed.caption')}</p>
          </div>
          <ul className="flex flex-col gap-0.5">
            {unconfirmed.names.map((name) => (
              <RankedRow
                key={name.name}
                name={<CrawlerName crawler={name} />}
                hint={name.name}
                detail={<Counts visits={name.visits} pages={name.pageViews} />}
                part={name.visits}
                whole={visits}
                most={most}
                besideOpeners={besideOpeners}
              />
            ))}
          </ul>
        </div>
      ) : null}
    </Card>
  );
}

interface CompanyRowProps {
  readonly company: AiCompany;
  /** Every AI crawler visit the card counts, which each share is of. */
  readonly visits: number;
  /** The busiest row on the card, which every bar is drawn against. */
  readonly most: number;
  /** Whether any company on the list opens, so this one lines its name up with theirs. */
  readonly besideOpeners: boolean;
}

/**
 * One company, and the crawlers of its that came.
 *
 * A company that sent one crawler names it beneath, as the list of sites names its one address:
 * saying so costs a line rather than a click. One that sent several opens to them, each with its own
 * share of the company's visits.
 */
function CompanyRow({ company, visits, most, besideOpeners }: CompanyRowProps) {
  const t = useTranslations('dashboard.aiCrawlers');
  const [open, setOpen] = useState(false);
  const held = useId();
  const opens = opensToCrawlers(company);
  const only = opens ? undefined : company.crawlers[0];
  const busiest = Math.max(...company.crawlers.map((crawler) => crawler.visits));

  return (
    <RankedRow
      name={
        <>
          <span className="block truncate">{company.name}</span>
          {only === undefined ? (
            <span className="block truncate text-xs text-foreground-muted">
              {t('crawlers', { count: company.crawlers.length })}
            </span>
          ) : (
            <CrawlerLine crawler={only} />
          )}
        </>
      }
      hint={company.name}
      detail={<Counts visits={company.visits} pages={company.pageViews} />}
      part={company.visits}
      whole={visits}
      most={most}
      opens={opens ? { open, controls: held, onToggle: () => setOpen(!open) } : undefined}
      besideOpeners={besideOpeners}
    >
      {opens ? (
        <div id={held} hidden={!open} className="ms-4 mt-1 mb-2 border-s border-border ps-3">
          <ul
            aria-label={t('crawlersOf', { company: company.name })}
            className="flex flex-col gap-0.5"
          >
            {company.crawlers.map((crawler) => (
              <RankedRow
                key={`${crawler.name}:${crawler.purpose}`}
                name={<CrawlerName crawler={crawler} />}
                hint={crawler.name === '' ? undefined : crawler.name}
                detail={<Counts visits={crawler.visits} pages={crawler.pageViews} />}
                part={crawler.visits}
                whole={company.visits}
                most={busiest}
              />
            ))}
          </ul>
        </div>
      ) : null}
    </RankedRow>
  );
}

/** Whether a company sent more than one crawler, and so opens to them. */
function opensToCrawlers(company: AiCompany): boolean {
  return company.crawlers.length > 1;
}

/** A crawler as a row names it: the name it gave, and what it is for beneath. */
function CrawlerName({ crawler }: { readonly crawler: AiCrawlerVisits }) {
  const t = useTranslations('dashboard.aiCrawlers');
  const purpose = PURPOSES[crawler.purpose];

  return (
    <>
      {crawler.name === '' ? (
        <span className="block truncate text-foreground-muted">{t('nameless')}</span>
      ) : (
        <span className="block truncate">{crawler.name}</span>
      )}
      {purpose === undefined ? null : (
        <span className="block truncate text-xs text-foreground-muted">
          {t(`purpose.${purpose}`)}
        </span>
      )}
    </>
  );
}

/** A company's one crawler, on the quiet line beneath the company's name. */
function CrawlerLine({ crawler }: { readonly crawler: AiCrawlerVisits }) {
  const t = useTranslations('dashboard.aiCrawlers');
  const purpose = PURPOSES[crawler.purpose];
  const name = crawler.name === '' ? t('nameless') : crawler.name;

  return (
    <span className="block truncate text-xs text-foreground-muted">
      {purpose === undefined ? name : t('crawler', { name, purpose: t(`purpose.${purpose}`) })}
    </span>
  );
}

/** How many visits a row stands for, and how many pages they asked for. */
function Counts({ visits, pages }: { readonly visits: number; readonly pages: number }) {
  const t = useTranslations('dashboard.aiCrawlers');

  return (
    <>
      {t('visits', { count: visits })}
      <span aria-hidden> · </span>
      {t('pages', { count: pages })}
    </>
  );
}

interface AiVisitsPictureProps {
  readonly site: Site;
  readonly window: AnalyticsWindow;
  readonly cut: AiPictureCut;
}

/**
 * The same visits over the period, cut as the picture above the lists is cut.
 *
 * Asked as that picture asks who came, so a screen already drawing who came reads this from what it
 * holds rather than asking again.
 */
function AiVisitsPicture({ site, window, cut }: AiVisitsPictureProps) {
  const series = useTrafficSeries(site.id, window, cut.granularity);
  const zone = readableZone(site.timeZoneId);
  const buckets = useMemo<Buckets>(
    () => ({ ...cut, timeZoneId: site.timeZoneId, zone }),
    [cut, site.timeZoneId, zone],
  );

  if (series.isError) {
    return <FailureNotice error={series.error} />;
  }

  if (series.isPending) {
    return <Settling />;
  }

  return <AiVisitsDrawn series={series.data} buckets={buckets} siteName={site.displayName} />;
}

interface AiVisitsDrawnProps {
  readonly series: TrafficSeries;
  readonly buckets: Buckets;
  readonly siteName: string;
}

/** The visits AI crawlers made, confirmed and claimed stacked apart, bucket by bucket. */
function AiVisitsDrawn({ series, buckets, siteName }: AiVisitsDrawnProps) {
  const t = useTranslations('dashboard.aiCrawlers');
  const chart = useTranslations('dashboard.chart');
  const { granularity, zone } = buckets;

  const confirmed = useMemo(() => visitsOf(series, CONFIRMED), [series]);
  const claimed = useMemo(() => visitsOf(series, CLAIMED), [series]);
  const totals = useMemo(
    () => confirmed.map((count, at) => count + (claimed[at] ?? 0)),
    [confirmed, claimed],
  );

  const stillJudging = useMemo(() => stillJudgingFrom(series), [series]);
  const note = judgingNote(
    stillJudging,
    judgedNoneOf(series, series.buckets.length, stillJudging),
    'who',
  );
  const { days, labels, rows, titles } = useWritten(series.buckets, series, buckets);
  const visits = useCallback((count: number) => chart('who.visits', { count }), [chart]);
  const figure = useFigure(days, NONE, visits);
  const quiet = useMemo(() => quietIn(days, stillJudging), [days, stillJudging]);
  const confirmedName = t('confirmed.title');
  const claimedName = t('claimed.title');

  const option = useCallback(
    (palette: ChartPalette) =>
      stackedOption(
        { labels, titles, granularity, figure, visits, drawing: 'columns', quiet },
        [
          { name: confirmedName, visits: confirmed, colour: palette.tones.automation },
          { name: claimedName, visits: claimed, colour: softened(palette.tones.automation) },
        ],
        palette,
      ),
    [
      labels,
      titles,
      granularity,
      figure,
      visits,
      quiet,
      confirmed,
      claimed,
      confirmedName,
      claimedName,
    ],
  );

  // The whole first, as the picture of who came puts it: the figure a reader came for is the one
  // that is there without scrolling the table sideways on a phone.
  const columns = useMemo<readonly Column[]>(
    () => [
      { key: 'whole', name: t('all'), values: totals, whole: true },
      { key: 'confirmed', name: confirmedName, values: confirmed },
      { key: 'claimed', name: claimedName, values: claimed },
    ],
    [t, totals, confirmed, claimed, confirmedName, claimedName],
  );

  return (
    <div className="flex flex-col gap-3">
      <Keys
        items={[
          { fill: 'bg-accent', label: confirmedName },
          { fill: 'bg-accent/50', label: claimedName },
        ]}
      />

      <Picture option={option} label={t('summary', { site: siteName })} />

      <PictureNotes
        cut={chart(`who.cut.${granularity}`, { zone })}
        cutShort={cutShortNote(granularity, quiet, days.length, 'columns')}
        judging={note}
        leftOut={null}
        against={null}
      />

      <FiguresTable
        days={days}
        rows={rows}
        buckets={buckets}
        columns={columns}
        stillJudging={stillJudging}
        missing={NONE}
        unsettled={NONE}
      />
    </div>
  );
}

/**
 * One kind of AI crawler's visits in every bucket, or nought in every bucket where the period held
 * none of that kind — an answer leaves out a category it never held.
 *
 * @param series The period's visits, bucket by bucket.
 * @param category The kind wanted.
 */
export function visitsOf(series: TrafficSeries, category: TrafficCategory): readonly number[] {
  return (
    series.groups.find((group) => group.category === category)?.sessions ??
    series.buckets.map(() => 0)
  );
}
