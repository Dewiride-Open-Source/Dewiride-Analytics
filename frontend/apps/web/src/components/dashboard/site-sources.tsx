'use client';

import { Share2 } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { type ReactNode, useCallback, useId, useState } from 'react';
import { Ring } from '@/components/charts/ring';
import {
  ListEmpty,
  ListSwitch,
  ListWaiting,
  RankedNav,
  RankedRow,
  SplitList,
  SplitRow,
} from '@/components/dashboard/ranked-list';
import { CrawlerWords } from '@/components/dashboard/verdict-badge';
import { Card } from '@/components/ui/card';
import { FailureNotice } from '@/components/ui/failure-notice';
import type { Population } from '@/lib/analytics/people-only';
import type { AnalyticsWindow } from '@/lib/analytics/period';
import { listedAs } from '@/lib/analytics/verdicts';
import type {
  CrawlerCategory,
  SiteSource,
  SourceCrawler,
  SourceKind,
  SourceListing,
} from '@/lib/api/schemas';
import type { ChartPalette } from '@/lib/charts/palette';
import { type SlicePaint, softened } from '@/lib/charts/ring';
import { useSourceAddresses, useSourceCrawlers, useSources } from '@/lib/queries/sites';

interface SiteSourcesProps {
  readonly siteId: string;
  readonly window: AnalyticsWindow;
  /** Whose figures the card counts. */
  readonly population: Population;
}

/** How many sources are shown at once, matching the lists around it. */
const PER_PAGE = 10;

/**
 * Where a website's visitors came from, over a period.
 *
 * One list read two ways rather than two cards, and they answer the same question at widening
 * detail. It opens on the overall shape — how much of an audience search brings, how much arrives
 * by nothing that named itself — because a list of website addresses answers that only for a
 * reader who already knows which of the names are search engines. Sites narrows it to who, and a
 * site opens to the addresses it sent its visitors from, which is where a shared page shows.
 * Switching returns to the top, since a position in one list means nothing in another.
 *
 * The screen above gives this a key that changes with the website and the period, so choosing
 * either starts a fresh list rather than leaving somebody on the fourth screenful of a list that
 * no longer exists.
 */
export function SiteSources({ siteId, window, population }: SiteSourcesProps) {
  const t = useTranslations('dashboard.sources');
  const [grouping, setGrouping] = useState<SourceListing>('kind');
  const [offset, setOffset] = useState(0);
  const sources = useSources(siteId, window, population, grouping, PER_PAGE, offset);

  function regroup(next: SourceListing) {
    setGrouping(next);
    setOffset(0);
  }

  if (sources.isError) {
    return <FailureNotice error={sources.error} />;
  }

  if (sources.isPending) {
    return <ListWaiting />;
  }

  if (sources.data.totalSources === 0) {
    return <ListEmpty icon={Share2} title={t('empty.title')} body={t('empty.body')} />;
  }

  return (
    <Card className="flex flex-col gap-4 p-5 sm:p-6">
      <header className="flex flex-wrap items-center justify-between gap-x-4 gap-y-3">
        <div className="flex flex-col gap-0.5">
          <h2 className="text-base font-semibold text-foreground">{t('title')}</h2>
          <p className="text-sm text-foreground-muted tabular-nums">
            {t('total', { count: sources.data.visitors })}
          </p>
        </div>
        <ListSwitch
          label={t('grouping.label')}
          options={[
            { value: 'kind', label: t('grouping.kind') },
            { value: 'site', label: t('grouping.site') },
          ]}
          value={grouping}
          onChange={regroup}
        />
      </header>

      {grouping === 'kind' ? (
        <SourceKinds
          sources={sources.data.sources}
          visitors={sources.data.visitors}
          siteId={siteId}
          window={window}
        />
      ) : (
        <ul className="flex flex-col gap-0.5">
          {sources.data.sources.map((source) => (
            <SiteRow
              key={keyOf(source)}
              source={source}
              visitors={sources.data.visitors}
              mostVisitors={sources.data.mostVisitors}
              besideOpeners={sources.data.sources.some(opens)}
              siteId={siteId}
              window={window}
              population={population}
            />
          ))}
        </ul>
      )}

      {/*
        Shown only when it is the answer rather than a footnote to it. A site whose visitors nearly
        all arrive naming nowhere reads as a site nothing links to, and without this the screen
        leaves that looking like a finding rather than what it usually is — people arriving by ways
        that do not carry a link.
      */}
      {mostlyDirect(sources.data.sources, sources.data.visitors) ? (
        <p className="rounded-md bg-surface-muted px-3 py-2 text-sm text-foreground-muted">
          {t('mostlyDirect')}
        </p>
      ) : null}

      <RankedNav
        label={t('nav.label')}
        offset={offset}
        shown={sources.data.sources.length}
        total={sources.data.totalSources}
        step={PER_PAGE}
        busy={sources.isFetching}
        onMove={setOffset}
      />
    </Card>
  );
}

interface SourceKindsProps {
  readonly sources: readonly SiteSource[];
  readonly visitors: number;
  readonly siteId: string;
  readonly window: AnalyticsWindow;
}

/**
 * How a period’s visitors divide between the ways they arrived.
 *
 * A closed handful of kinds that every visitor falls into exactly one of, so it is drawn as a ring
 * and named in a list rather than ranked against itself: what somebody wants from this view is the
 * proportion between the ways, not which of four is in front.
 *
 * The engine’s word for a kind is a wire format rather than something to put in front of a reader,
 * so it is looked up in the message catalogue and shown in the reader’s own language. The row of
 * crawlers opens to who they were, as it does on the list of sites.
 */
function SourceKinds({ sources, visitors, siteId, window }: SourceKindsProps) {
  const t = useTranslations('dashboard.sources');
  const kinds = useTranslations('dashboard.sources.kind');

  const named = useCallback(
    (slice: SourceSlice) => (slice === 'direct' || slice === 'crawlers' ? t(slice) : kinds(slice)),
    [t, kinds],
  );

  const slices = useCallback(
    (palette: ChartPalette) =>
      sources.map((source) => {
        const slice = sliceOf(source);

        return {
          name: named(slice),
          value: source.visitors,
          colour: SOURCE_PAINTS[slice].colour(palette),
        };
      }),
    [sources, named],
  );

  return (
    <SplitList ring={<Ring slices={slices} label={t('ring')} />}>
      {sources.map((source) => {
        const slice = sliceOf(source);

        return (
          <KindRow
            key={keyOf(source)}
            source={source}
            fill={SOURCE_PAINTS[slice].fill}
            name={named(slice)}
            visitors={visitors}
            // Only the row of crawlers opens here: a kind holds addresses, but never opens to them.
            besideOpeners={sources.some((part) => part.crawlers)}
            siteId={siteId}
            window={window}
          />
        );
      })}
    </SplitList>
  );
}

interface KindRowProps {
  readonly source: SiteSource;
  /** The colour the kind is drawn in on the ring, as a class. */
  readonly fill: string;
  /** What the kind is called, already in the reader's language. */
  readonly name: string;
  /** Visitors across the whole period, which the row's share is taken against. */
  readonly visitors: number;
  /** Whether any row on screen opens, so this one lines its dot up with theirs. */
  readonly besideOpeners: boolean;
  readonly siteId: string;
  readonly window: AnalyticsWindow;
}

/** One way of arriving, and for the crawlers, who they were. */
function KindRow({ source, fill, name, visitors, besideOpeners, siteId, window }: KindRowProps) {
  const [open, setOpen] = useState(false);
  const held = useId();

  return (
    <SplitRow
      fill={fill}
      name={<span className="text-sm text-foreground">{name}</span>}
      detail={<Counts source={source} />}
      part={source.visitors}
      whole={visitors}
      opens={source.crawlers ? { open, controls: held, onToggle: () => setOpen(!open) } : undefined}
      besideOpeners={besideOpeners}
    >
      {source.crawlers ? (
        <Opened id={held} open={open}>
          <SourceCrawlers siteId={siteId} window={window} />
        </Opened>
      ) : null}
    </SplitRow>
  );
}

interface SiteRowProps {
  readonly source: SiteSource;
  /** Visitors across the whole period, which the row's share is taken against. */
  readonly visitors: number;
  /** Visitors from the busiest source, which the row's bar is drawn against. */
  readonly mostVisitors: number;
  /** Whether any row on screen opens, so this one lines its name up with theirs. */
  readonly besideOpeners: boolean;
  readonly siteId: string;
  readonly window: AnalyticsWindow;
  readonly population: Population;
}

/**
 * One site that sent visitors, and the addresses it sent them from.
 *
 * A site whose visitors all came from one address names it beneath, when the address is not its
 * name already: Google Classroom is a page at classroom.google.com, and saying so costs a line
 * rather than a click. A site with several opens to them, and the row of crawlers opens to who they
 * were; either is only asked for then, since most rows are never opened.
 */
function SiteRow({
  source,
  visitors,
  mostVisitors,
  besideOpeners,
  siteId,
  window,
  population,
}: SiteRowProps) {
  const [open, setOpen] = useState(false);
  const held = useId();

  return (
    <RankedRow
      name={<SiteName source={source} />}
      hint={source.source === '' ? undefined : source.source}
      detail={<Counts source={source} />}
      part={source.visitors}
      whole={visitors}
      most={mostVisitors}
      opens={opens(source) ? { open, controls: held, onToggle: () => setOpen(!open) } : undefined}
      besideOpeners={besideOpeners}
    >
      {opens(source) ? (
        <Opened id={held} open={open}>
          {source.crawlers ? (
            <SourceCrawlers siteId={siteId} window={window} />
          ) : (
            <SiteAddresses
              site={source.site}
              siteId={siteId}
              window={window}
              population={population}
            />
          )}
        </Opened>
      ) : null}
    </RankedRow>
  );
}

interface OpenedProps {
  /** What the row that opens it says it controls. */
  readonly id: string;
  readonly open: boolean;
  /** What it holds, which is only put on the page — and so only asked for — once it is open. */
  readonly children: ReactNode;
}

/** What a row opens to, set in beneath it. Present while closed, so the row can name it. */
function Opened({ id, open, children }: OpenedProps) {
  return (
    <div id={id} hidden={!open} className="ms-4 mt-1 mb-2 border-s border-border ps-3">
      {open && children}
    </div>
  );
}

/**
 * What a site's row is called.
 *
 * Written as text and never as a link. The name and its addresses come from whoever visited the
 * site, so a clickable one would put a stranger’s destination a mis-click away from the person
 * reading their own numbers.
 */
function SiteName({ source }: { readonly source: SiteSource }) {
  const t = useTranslations('dashboard.sources');

  if (source.crawlers) {
    return <span className="text-foreground-muted">{t('crawlers')}</span>;
  }

  if (source.source === '') {
    return <span className="text-foreground-muted">{t('direct')}</span>;
  }

  return (
    <>
      <span className="block truncate">{source.source}</span>
      {opensToAddresses(source) ? (
        <span className="block truncate text-xs text-foreground-muted">
          {t('addresses', { count: source.addresses })}
        </span>
      ) : null}
      {source.onlyAddress !== '' && source.onlyAddress !== source.source ? (
        <bdi dir="ltr" className="block truncate text-xs text-foreground-muted">
          {source.onlyAddress}
        </bdi>
      ) : null}
    </>
  );
}

interface SiteAddressesProps {
  /** The site as the list of sites names it. */
  readonly site: string;
  readonly siteId: string;
  readonly window: AnalyticsWindow;
  readonly population: Population;
}

/**
 * The addresses one site sent a period's visitors from, busiest first.
 *
 * Each share is of the site's own visitors rather than of the period's, because what somebody
 * opening a row asks is how that site's visitors divide between its addresses — and the shares
 * add up to the site, with the site's own share stated on the row above them.
 */
function SiteAddresses({ site, siteId, window, population }: SiteAddressesProps) {
  const t = useTranslations('dashboard.sources');
  const [offset, setOffset] = useState(0);
  const addresses = useSourceAddresses(siteId, window, population, site, PER_PAGE, offset);

  if (addresses.isError) {
    return <FailureNotice error={addresses.error} className="my-2" />;
  }

  if (addresses.isPending) {
    return <div className="my-1 h-20 animate-pulse rounded-md bg-surface-muted" />;
  }

  if (addresses.data.totalSources === 0) {
    return <p className="px-2.5 py-2 text-sm text-foreground-muted">{t('noAddresses')}</p>;
  }

  return (
    <div className="flex flex-col gap-2">
      <ul aria-label={t('addressesOf', { site })} className="flex flex-col gap-0.5">
        {addresses.data.sources.map((address) => (
          <RankedRow
            key={address.source}
            name={<AddressName address={address.source} />}
            hint={address.source}
            dir="ltr"
            detail={<Counts source={address} />}
            part={address.visitors}
            whole={addresses.data.visitors}
            most={addresses.data.mostVisitors}
          />
        ))}
      </ul>
      <RankedNav
        label={t('addressesNav', { site })}
        offset={offset}
        shown={addresses.data.sources.length}
        total={addresses.data.totalSources}
        step={PER_PAGE}
        busy={addresses.isFetching}
        onMove={setOffset}
      />
    </div>
  );
}

/**
 * One address, as the site it is on with the rest of it quieter beside it, so a list of pages on
 * one site still reads as a list of pages rather than of near-identical addresses.
 */
function AddressName({ address }: { readonly address: string }) {
  const at = address.indexOf('/');

  if (at < 0) {
    return address;
  }

  return (
    <>
      {address.slice(0, at)}
      <span className="text-foreground-muted">{address.slice(at)}</span>
    </>
  );
}

interface SourceCrawlersProps {
  readonly siteId: string;
  readonly window: AnalyticsWindow;
}

/**
 * Who the crawlers on a period's list of sources were, under the kind of crawler each was judged to
 * be.
 *
 * The kinds come in one order whatever their sizes, so somebody looking for one finds it in the same
 * place every time, and a crawler that only says it is an AI one sits beside the confirmed AI
 * crawlers and apart from them. Each share is of the crawlers' own visitors, as the addresses inside
 * a site are of the site's, and every bar is drawn against the busiest crawler of any kind.
 */
function SourceCrawlers({ siteId, window }: SourceCrawlersProps) {
  const t = useTranslations('dashboard.sources');
  const crawlers = useSourceCrawlers(siteId, window);

  if (crawlers.isError) {
    return <FailureNotice error={crawlers.error} className="my-2" />;
  }

  if (crawlers.isPending) {
    return <div className="my-1 h-20 animate-pulse rounded-md bg-surface-muted" />;
  }

  const rows = crawlers.data.crawlers;

  if (rows.length === 0) {
    return <p className="px-2.5 py-2 text-sm text-foreground-muted">{t('noCrawlers')}</p>;
  }

  const visitors = visitorsOf(rows);
  const most = Math.max(...rows.map((row) => row.visitors));

  return (
    <div className="flex flex-col gap-3">
      {CRAWLER_KINDS.map((category) => {
        const kind = rows.filter((row) => row.category === category);

        return kind.length === 0 ? null : (
          <CrawlerKind
            key={category}
            category={category}
            crawlers={kind}
            visitors={visitors}
            most={most}
          />
        );
      })}
    </div>
  );
}

interface CrawlerKindProps {
  readonly category: CrawlerCategory;
  /** The crawlers judged to be of this kind, busiest first. */
  readonly crawlers: readonly SourceCrawler[];
  /** Visitors who were crawlers of any kind, which each row's share is taken against. */
  readonly visitors: number;
  /** Visitors from the busiest crawler of any kind, which each row's bar is drawn against. */
  readonly most: number;
}

/** The crawlers judged to be one kind of crawler, under the kind's name and how many they were. */
function CrawlerKind({ category, crawlers, visitors, most }: CrawlerKindProps) {
  const t = useTranslations('dashboard.sources');
  const heading = useId();

  return (
    <div className="flex flex-col gap-0.5">
      <div className="flex items-baseline justify-between gap-3 px-2.5">
        <h3 id={heading} className="text-xs font-medium text-foreground-muted">
          {t(`crawlerKind.${category}`)}
        </h3>
        <span className="text-xs text-foreground-muted tabular-nums">
          {t('visitors', { count: visitorsOf(crawlers) })}
        </span>
      </div>
      <ul aria-labelledby={heading} className="flex flex-col gap-0.5">
        {crawlers.map((crawler) => (
          <RankedRow
            key={`${crawler.crawler}:${crawler.company}`}
            name={<CrawlerListed crawler={crawler} />}
            detail={<Counts source={crawler} />}
            part={crawler.visitors}
            whole={visitors}
            most={most}
          />
        ))}
      </ul>
    </div>
  );
}

/**
 * One crawler on the list, as Live and the list of visits name it. One that gave no name this
 * product knows is said to be that rather than left blank: the row still stands for visitors.
 */
function CrawlerListed({ crawler }: { readonly crawler: SourceCrawler }) {
  const t = useTranslations('dashboard.sources');
  const name = listedAs(crawler.crawler, crawler.company);

  return name === null ? (
    <span className="text-foreground-muted">{t('nameless')}</span>
  ) : (
    <CrawlerWords name={name} />
  );
}

/**
 * The kinds of crawler a list of them is divided into, in the order they are shown: the confirmed
 * kinds first, then the crawlers that only said they were AI ones, then every other crawler.
 */
const CRAWLER_KINDS: readonly CrawlerCategory[] = [
  'known-search-crawler',
  'known-ai-crawler',
  'suspected-ai-crawler',
  'generic-web-crawler',
];

function visitorsOf(crawlers: readonly SourceCrawler[]): number {
  return crawlers.reduce((sum, crawler) => sum + crawler.visitors, 0);
}

/** Whether a site sent its visitors from more than one address, and so opens to them. */
function opensToAddresses(source: SiteSource): boolean {
  return source.addresses > 1;
}

/** Whether a row opens: to the addresses a site sent its visitors from, or to who the crawlers were. */
function opens(source: SiteSource): boolean {
  return source.crawlers || opensToAddresses(source);
}

/** How many visitors a row stands for, and how much they read. */
function Counts({ source }: { readonly source: Pick<SiteSource, 'visitors' | 'pageViews'> }) {
  const t = useTranslations('dashboard.sources');

  return (
    <>
      {t('visitors', { count: source.visitors })}
      <span aria-hidden> · </span>
      {t('views', { count: source.pageViews })}
    </>
  );
}

/**
 * What a row is, once the kinds this screen has no word for have been folded into the one it has.
 *
 * A kind the catalogue does not know falls back to the same answer the engine gives anything it
 * does not recognise, which is the only honest one available: it came from a link somewhere.
 * Naming it as anything more particular would be a claim nothing supports.
 */
type SourceSlice = SourceKind | 'direct' | 'crawlers';

/** The kinds this screen has words for, so an unrecognised one cannot reach a reader raw. */
const KINDS: readonly SourceKind[] = ['search', 'assistant', 'social', 'link'];

/**
 * The colour each way of arriving is drawn in.
 *
 * Two hues in two weights, and a grey in two for the rows nothing sent: the visitors who named
 * nowhere at all, and the crawlers, which never name anywhere. They differ in lightness as well as
 * in colour, so the ring still divides for a reader who cannot separate the hues — and every kind
 * is named in the list beside it, behind a dot of its own.
 */
const SOURCE_PAINTS: Readonly<Record<SourceSlice, SlicePaint>> = {
  search: { fill: 'bg-chart-1', colour: (palette) => palette.series[0] },
  assistant: { fill: 'bg-chart-2', colour: (palette) => palette.series[1] },
  social: { fill: 'bg-chart-1/50', colour: (palette) => softened(palette.series[0]) },
  link: { fill: 'bg-chart-2/50', colour: (palette) => softened(palette.series[1]) },
  direct: { fill: 'bg-foreground-subtle', colour: (palette) => palette.subtle },
  crawlers: { fill: 'bg-foreground-subtle/50', colour: (palette) => softened(palette.subtle) },
};

function sliceOf(source: SiteSource): SourceSlice {
  if (source.crawlers) {
    return 'crawlers';
  }

  if (source.source === '') {
    return 'direct';
  }

  return isKnownKind(source.source) ? source.source : 'link';
}

function isKnownKind(value: string): value is SourceKind {
  return (KINDS as readonly string[]).includes(value);
}

/**
 * What tells one row from another on either list. The row of crawlers and the row of arrivals that
 * named nowhere share an empty name, so neither can be keyed by its name alone.
 */
function keyOf(source: SiteSource): string {
  if (source.crawlers) {
    return 'crawlers';
  }

  return source.source === '' ? 'direct' : source.source;
}

/**
 * Whether most of a period's visitors arrived naming nowhere at all.
 *
 * Only the slice on screen is examined, and that is sufficient: sources are ordered by how many
 * visitors they sent, so one holding more than half of them is always the first row.
 */
function mostlyDirect(sources: readonly SiteSource[], visitors: number): boolean {
  const direct = sources.find((source) => source.source === '' && !source.crawlers);

  return direct !== undefined && direct.visitors * 2 > visitors;
}
