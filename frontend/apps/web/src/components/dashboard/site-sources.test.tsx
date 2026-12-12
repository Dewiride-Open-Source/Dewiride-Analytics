import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SiteSources } from '@/components/dashboard/site-sources';
import type { Population } from '@/lib/analytics/people-only';
import { softened } from '@/lib/charts/ring';
import { PALETTE, ringParts } from '@/test/drawing';
import { type Engine, engineDoing, engineStopped, respondWith } from '@/test/engine';
import { renderScreen } from '@/test/harness';

/**
 * Stands in for the drawing surface, so that what the ring would be told to draw can be read as
 * an object rather than looked for among pixels on a canvas.
 */
vi.mock('@/components/charts/chart', async () => ({ ...(await import('@/test/drawing')) }));

afterEach(() => {
  vi.unstubAllGlobals();
});

const SITE_ID = '01a013fa-49d6-77be-b65d-20ec86e9df78';
const FROM = '2026-08-11T00:00:00+00:00';
const TO = '2026-08-18T00:00:00+00:00';
const WINDOW = { from: FROM, to: TO };

/** The view the card opens on: five kinds, one of which is arrivals that named nowhere. */
const KINDS = [
  {
    source: '',
    site: '',
    visitors: 402,
    pageViews: 913,
    addresses: 0,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'search',
    site: '',
    visitors: 271,
    pageViews: 640,
    addresses: 4,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'link',
    site: '',
    visitors: 96,
    pageViews: 210,
    addresses: 3,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'social',
    site: '',
    visitors: 44,
    pageViews: 78,
    addresses: 2,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'assistant',
    site: '',
    visitors: 12,
    pageViews: 25,
    addresses: 1,
    onlyAddress: '',
    crawlers: false,
  },
];

/**
 * The sites behind them: one sent visitors from several addresses, one from a single address that
 * is not its name, and one from a single address that is.
 */
const SITES = [
  {
    source: '',
    site: '',
    visitors: 402,
    pageViews: 913,
    addresses: 0,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'Google',
    site: 'Google',
    visitors: 271,
    pageViews: 640,
    addresses: 3,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'news.ycombinator.com',
    site: 'news.ycombinator.com',
    visitors: 96,
    pageViews: 210,
    addresses: 2,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'Google Classroom',
    site: 'Google Classroom',
    visitors: 51,
    pageViews: 95,
    addresses: 1,
    onlyAddress: 'classroom.google.com',
    crawlers: false,
  },
  {
    source: 'lobste.rs',
    site: 'lobste.rs',
    visitors: 5,
    pageViews: 11,
    addresses: 1,
    onlyAddress: 'lobste.rs',
    crawlers: false,
  },
];

/**
 * A period in which crawlers came as well, asked about everybody: they are a row of their own
 * beside the visitors who named nowhere, both with an empty name.
 */
const CRAWLED = [
  {
    source: '',
    site: '',
    visitors: 402,
    pageViews: 913,
    addresses: 0,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'search',
    site: '',
    visitors: 271,
    pageViews: 640,
    addresses: 4,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: '',
    site: '',
    visitors: 140,
    pageViews: 2210,
    addresses: 0,
    onlyAddress: '',
    crawlers: true,
  },
  {
    source: 'link',
    site: '',
    visitors: 96,
    pageViews: 210,
    addresses: 3,
    onlyAddress: '',
    crawlers: false,
  },
];

/** The same period as sites. */
const CRAWLED_SITES = [
  {
    source: '',
    site: '',
    visitors: 402,
    pageViews: 913,
    addresses: 0,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: 'Google',
    site: 'Google',
    visitors: 271,
    pageViews: 640,
    addresses: 3,
    onlyAddress: '',
    crawlers: false,
  },
  {
    source: '',
    site: '',
    visitors: 140,
    pageViews: 2210,
    addresses: 0,
    onlyAddress: '',
    crawlers: true,
  },
];

/**
 * Who the crawlers of that period were, busiest first as the engine lists them, adding up to the
 * row of crawlers. The busiest only said it was an AI crawler, so a list kept in order of size would
 * put it ahead of every crawler that was confirmed.
 */
const CRAWLERS = [
  {
    category: 'suspected-ai-crawler',
    crawler: 'meta-webindexer',
    company: '',
    visitors: 60,
    pageViews: 90,
  },
  { category: 'generic-web-crawler', crawler: '', company: '', visitors: 30, pageViews: 31 },
  {
    category: 'known-search-crawler',
    crawler: 'Baiduspider',
    company: 'Baidu',
    visitors: 25,
    pageViews: 40,
  },
  {
    category: 'known-search-crawler',
    crawler: 'Googlebot',
    company: 'Google',
    visitors: 15,
    pageViews: 2000,
  },
  {
    category: 'known-ai-crawler',
    crawler: 'GPTBot',
    company: 'OpenAI',
    visitors: 6,
    pageViews: 30,
  },
  { category: 'generic-web-crawler', crawler: '', company: 'Google', visitors: 4, pageViews: 19 },
];

/** What each site with more than one address opens to. */
const ADDRESSES: Readonly<Record<string, readonly unknown[]>> = {
  Google: [
    {
      source: 'google.com',
      site: 'Google',
      visitors: 200,
      pageViews: 450,
      addresses: 1,
      onlyAddress: 'google.com',
      crawlers: false,
    },
    {
      source: 'google.co.in',
      site: 'Google',
      visitors: 60,
      pageViews: 150,
      addresses: 1,
      onlyAddress: 'google.co.in',
      crawlers: false,
    },
    {
      source: 'com.google.android.googlequicksearchbox',
      site: 'Google',
      visitors: 11,
      pageViews: 40,
      addresses: 1,
      onlyAddress: 'com.google.android.googlequicksearchbox',
      crawlers: false,
    },
  ],
  'news.ycombinator.com': [
    {
      source: 'news.ycombinator.com/item',
      site: 'news.ycombinator.com',
      visitors: 60,
      pageViews: 150,
      addresses: 1,
      onlyAddress: 'news.ycombinator.com/item',
      crawlers: false,
    },
    {
      source: 'news.ycombinator.com',
      site: 'news.ycombinator.com',
      visitors: 36,
      pageViews: 60,
      addresses: 1,
      onlyAddress: 'news.ycombinator.com',
      crawlers: false,
    },
  ],
};

/** One website with more sources than fit on a screen, answered a slice at a time. */
const MANY = Array.from({ length: 23 }, (_, rank) => {
  const name = `sender-${String.fromCharCode(65 + rank)}.test`;

  return {
    source: name,
    site: name,
    visitors: 50 - rank,
    pageViews: 100 - rank,
    addresses: 1,
    onlyAddress: name,
    crawlers: false,
  };
});

/** One site that sent its visitors from more addresses than fit beneath it at once. */
const SPREAD = Array.from({ length: 14 }, (_, rank) => ({
  source: `spread.test/post-${rank + 1}`,
  site: 'spread.test',
  visitors: 30 - rank,
  pageViews: 60 - rank,
  addresses: 1,
  onlyAddress: `spread.test/post-${rank + 1}`,
  crawlers: false,
}));

function askedIn(path: string): URLSearchParams {
  return new URLSearchParams(path.slice(path.indexOf('?') + 1));
}

function groupingIn(path: string): string {
  return askedIn(path).get('grouping') ?? 'kind';
}

/**
 * One list, answered whichever way it is asked for.
 *
 * The period sent more visitors than the rows listed, as it does on any real site.
 */
function engineWith(sources: readonly unknown[], visitors = 40, totalSources = sources.length) {
  return engineDoing(async (path) =>
    respondWith(200, {
      from: FROM,
      to: TO,
      grouping: groupingIn(path),
      visitors,
      totalSources,
      mostVisitors: 402,
      sources,
    }),
  );
}

/**
 * Answers the overall view and the sites from their own lists, and a site's addresses from the
 * list it opens to, slicing whichever was asked for. A site's addresses are counted against the
 * site's own visitors, as the engine counts them.
 */
function engineWithAll(
  kinds: readonly unknown[],
  sites: readonly unknown[],
  addresses: Readonly<Record<string, readonly unknown[]>> = ADDRESSES,
  crawlers: readonly unknown[] = CRAWLERS,
): Engine {
  return engineDoing(async (path) => {
    if (asksForCrawlers(path)) {
      return respondWith(200, { from: FROM, to: TO, crawlers });
    }

    const asked = askedIn(path);
    const grouping = asked.get('grouping') ?? 'kind';
    const offset = Number(asked.get('offset') ?? 0);
    const limit = Number(asked.get('limit') ?? 10);
    const all = listFor(grouping, asked.get('within') ?? '', kinds, sites, addresses);
    const counts = all as readonly { visitors: number }[];

    return respondWith(200, {
      from: FROM,
      to: TO,
      grouping,
      visitors: grouping === 'address' ? counts.reduce((sum, row) => sum + row.visitors, 0) : 500,
      totalSources: all.length,
      mostVisitors: grouping === 'address' ? (counts[0]?.visitors ?? 0) : 402,
      sources: all.slice(offset, offset + limit),
    });
  });
}

function listFor(
  grouping: string,
  within: string,
  kinds: readonly unknown[],
  sites: readonly unknown[],
  addresses: Readonly<Record<string, readonly unknown[]>>,
): readonly unknown[] {
  if (grouping === 'address') {
    return addresses[within] ?? [];
  }

  return grouping === 'site' ? sites : kinds;
}

/** Whether a question is about who the crawlers were, rather than a list of sources. */
function asksForCrawlers(path: string): boolean {
  return path.slice(0, path.indexOf('?')).endsWith('/sources/crawlers');
}

function show(population: Population = 'everybody') {
  return renderScreen(<SiteSources siteId={SITE_ID} window={WINDOW} population={population} />);
}

/** Renders and switches to the list of sites, the way somebody reading the card would. */
async function showingSites(population: Population = 'everybody') {
  show(population);

  await screen.findByRole('radio', { name: 'Sites' });
  await userEvent.click(screen.getByRole('radio', { name: 'Sites' }));
}

/** The row for a site that opens, found by what it is called. */
async function opener(name: RegExp): Promise<HTMLElement> {
  return screen.findByRole('button', { name });
}

describe('how a website’s visitors found it', () => {
  /** Kept to people, every question the card asks is asked of them and of nobody else. */
  it('asks about the people when the card is kept to them', async () => {
    const engine = engineWith(KINDS, 825);

    show('people');

    await screen.findByText('Search engines');

    expect(engine.all().every((sent) => sent.path.includes('only=people'))).toBe(true);
  });
  /**
   * The question a list of website addresses cannot answer: how much of an audience search
   * brings, without the reader already knowing which of the names are search engines.
   */
  it('opens on the overall shape rather than on a list of addresses', async () => {
    engineWith(KINDS, 825);

    show();

    expect(await screen.findByText('Search engines')).toBeInTheDocument();
    expect(screen.getByText('Social networks')).toBeInTheDocument();
    expect(screen.getByText('Links from other sites')).toBeInTheDocument();
  });

  /**
   * Kept apart from search rather than folded into it. Somebody who arrives having been told
   * about a page did not read a list of results and choose it.
   */
  it('counts arrivals from an assistant as their own kind', async () => {
    engineWith(KINDS, 825);

    show();

    expect(await screen.findByText('AI assistants')).toBeInTheDocument();
  });

  it('says how many visitors each kind sent, and how much they read', async () => {
    engineWith(KINDS, 825);

    show();

    expect(await screen.findByText(/271 visitors/)).toBeInTheDocument();
    expect(screen.getByText(/640 views/)).toBeInTheDocument();
  });

  /**
   * The engine's word for a kind is a wire format. Showing it raw would put a developer's
   * vocabulary in front of a reader, and would not translate.
   */
  /**
   * Four ways in and the visitors who named none, every visitor in exactly one of them — so the
   * five account for the whole the card states rather than heading a longer list.
   */
  it('draws the ways in as parts of a single whole', async () => {
    engineWith(KINDS, 825);

    show();

    await screen.findByText('Search engines');

    expect(ringParts().map((part) => part.name)).toStrictEqual([
      'Came straight here',
      'Search engines',
      'Links from other sites',
      'Social networks',
      'AI assistants',
    ]);
  });

  it('announces what the drawing shows, since a ring tells a screen reader nothing', async () => {
    engineWith(KINDS, 825);

    show();

    expect(
      await screen.findByRole('img', { name: 'The share of visitors arriving each way.' }),
    ).toBeInTheDocument();
  });

  /**
   * The same fallback the words already make, made in the colours as well: naming it as anything
   * more particular would be a claim nothing supports.
   */
  it('gives a kind it has no word for the name and the colour of a plain link', async () => {
    engineWith(
      [
        {
          source: 'newsletter',
          site: '',
          visitors: 5,
          pageViews: 9,
          addresses: 1,
          onlyAddress: '',
          crawlers: false,
        },
      ],
      5,
    );

    show();

    expect(await screen.findByText('Links from other sites')).toBeInTheDocument();
    expect(ringParts()[0]?.name).toBe('Links from other sites');
  });

  it('never shows the engine’s own word for a kind', async () => {
    engineWith(KINDS, 825);

    show();

    await screen.findByText('Search engines');

    expect(screen.queryByText('search')).not.toBeInTheDocument();
    expect(screen.queryByText('assistant')).not.toBeInTheDocument();
  });
});

describe('where a website’s visitors come from', () => {
  it('names the sites that sent them', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    expect(await screen.findByText('Google')).toBeInTheDocument();
    expect(screen.getByText('news.ycombinator.com')).toBeInTheDocument();
  });

  /**
   * A slice is one screenful of a longer list, so a share taken against the rows shown would put
   * the busiest source of a widely-linked site at several times the share it has.
   */
  /**
   * A ring says these are the parts of one thing, which is false of one screenful of a list that
   * runs on past it.
   */
  it('draws no ring beside a list that is only part of a longer one', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    expect(await screen.findByText('Google')).toBeInTheDocument();
    expect(screen.queryByRole('img')).not.toBeInTheDocument();
  });

  it('takes a share against the whole period rather than against the rows shown', async () => {
    engineWith(KINDS, 825);

    show();

    expect(await screen.findByText('49%')).toBeInTheDocument();
    expect(screen.getByText('33%')).toBeInTheDocument();
  });

  it('writes a share too small to round to a whole per cent with a decimal', async () => {
    engineWith(
      [
        {
          source: 'lobste.rs',
          site: 'lobste.rs',
          visitors: 2,
          pageViews: 3,
          addresses: 1,
          onlyAddress: 'lobste.rs',
          crawlers: false,
        },
      ],
      462,
    );

    await showingSites();

    expect(await screen.findByText('0.4%')).toBeInTheDocument();
  });

  /**
   * Typing an address in, opening a bookmark and following a link from an application all look
   * the same here, and together they are usually the largest row on the list. Leaving them out
   * would take every share on the screen against a total that excluded most of the audience.
   */
  it('shows the visitors who arrived naming nowhere rather than leaving them out', async () => {
    engineWith(KINDS, 825);

    show();

    expect(await screen.findByText('Came straight here')).toBeInTheDocument();
  });

  it('says a single visitor is one rather than a plural', async () => {
    engineWith(
      [
        {
          source: 'lobste.rs',
          site: 'lobste.rs',
          visitors: 1,
          pageViews: 1,
          addresses: 1,
          onlyAddress: 'lobste.rs',
          crawlers: false,
        },
      ],
      1,
    );

    await showingSites();

    expect(await screen.findByText('1 visitor')).toBeInTheDocument();
  });

  /**
   * A site nearly all of whose visitors arrive naming nowhere reads as a site nothing links to,
   * which is almost never what it means.
   */
  it('explains itself when almost everybody came straight here', async () => {
    engineWith(
      [
        {
          source: '',
          site: '',
          visitors: 132,
          pageViews: 380,
          addresses: 0,
          onlyAddress: '',
          crawlers: false,
        },
        {
          source: 'lobste.rs',
          site: 'lobste.rs',
          visitors: 2,
          pageViews: 5,
          addresses: 1,
          onlyAddress: 'lobste.rs',
          crawlers: false,
        },
      ],
      134,
    );

    show();

    expect(await screen.findByText(/typed in, bookmarked/)).toBeInTheDocument();
  });

  it('says nothing of the sort when most visitors were sent by somebody', async () => {
    engineWith(KINDS, 825);

    show();

    await screen.findByText('Search engines');

    expect(screen.queryByText(/typed in, bookmarked/)).not.toBeInTheDocument();
  });

  /**
   * A crawler names nowhere, so counted by how it arrived it would swell the visitors who came
   * straight here with machinery nobody sent. It is a part of the whole on its own instead, in a
   * weight of grey the visitors who named nowhere do not share.
   */
  it('counts crawlers as a part of their own rather than as visitors who came straight here', async () => {
    engineWith(CRAWLED, 825);

    show();

    await screen.findByText('Crawlers');

    expect(screen.getByText('Came straight here')).toBeInTheDocument();
    expect(ringParts()).toStrictEqual([
      { name: 'Came straight here', value: 402, itemStyle: { color: PALETTE.subtle } },
      { name: 'Search engines', value: 271, itemStyle: { color: PALETTE.series[0] } },
      { name: 'Crawlers', value: 140, itemStyle: { color: softened(PALETTE.subtle) } },
      {
        name: 'Links from other sites',
        value: 96,
        itemStyle: { color: softened(PALETTE.series[1]) },
      },
    ]);
  });

  it('names the crawlers among the sites, apart from the visitors who came straight here', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    await showingSites();

    expect(await screen.findByText('Crawlers')).toBeInTheDocument();
    expect(screen.getByText('Came straight here')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Came straight here/ })).not.toBeInTheDocument();
  });

  /**
   * The note explains people arriving by ways that carry no link. Crawlers are not people
   * arriving, so however many there were, they are no reason to show it.
   */
  it('does not explain crawlers as visitors who came straight here', async () => {
    engineWith(
      [
        {
          source: '',
          site: '',
          visitors: 300,
          pageViews: 1900,
          addresses: 0,
          onlyAddress: '',
          crawlers: true,
        },
        {
          source: '',
          site: '',
          visitors: 20,
          pageViews: 41,
          addresses: 0,
          onlyAddress: '',
          crawlers: false,
        },
        {
          source: 'lobste.rs',
          site: 'lobste.rs',
          visitors: 5,
          pageViews: 11,
          addresses: 1,
          onlyAddress: 'lobste.rs',
          crawlers: false,
        },
      ],
      325,
    );

    show();

    await screen.findByText('Crawlers');

    expect(screen.queryByText(/typed in, bookmarked/)).not.toBeInTheDocument();
  });

  /**
   * The address is written by whoever visited the site. A clickable one would put a stranger's
   * destination a mis-click away from somebody reading their own numbers.
   */
  it('never makes a source clickable', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    await screen.findByText('Google');

    expect(screen.queryByRole('link')).not.toBeInTheDocument();
  });

  it('explains itself rather than showing an empty box when nothing has sent anybody', async () => {
    engineWith([], 0, 0);

    show();

    expect(await screen.findByText('Nothing has sent visitors yet')).toBeInTheDocument();
  });

  it('says so plainly when the engine cannot be reached', async () => {
    engineStopped();

    show();

    expect(await screen.findByText("Can't reach Dewiride Analytics")).toBeInTheDocument();
  });
});

describe('opening a site to the addresses it sent visitors from', () => {
  /**
   * Google Classroom is a page at classroom.google.com. Saying so costs a line rather than a
   * press, and the row has nothing else to open to.
   */
  it('names the one address a site sent its visitors from, where that is not its name', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    expect(await screen.findByText('Google Classroom')).toBeInTheDocument();
    expect(screen.getByText('classroom.google.com')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Google Classroom/ })).not.toBeInTheDocument();
  });

  it('says nothing more of a site whose one address is its name', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    expect(await screen.findAllByText('lobste.rs')).toHaveLength(1);
  });

  it('says how many addresses a site sent its visitors from', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    expect(await opener(/^Google\s*3 addresses/)).toHaveAttribute('aria-expanded', 'false');
  });

  /** Most rows are never opened, so nothing is asked about an address until one is. */
  it('asks for a site’s addresses only once somebody opens it', async () => {
    const engine = engineWithAll(KINDS, SITES);

    await showingSites();
    await opener(/^Google/);

    expect(engine.all().some((sent) => groupingIn(sent.path) === 'address')).toBe(false);

    await userEvent.click(await opener(/^Google/));

    expect(await screen.findByText('google.co.in')).toBeInTheDocument();

    const asked = engine.all().filter((sent) => groupingIn(sent.path) === 'address');

    expect(asked).toHaveLength(1);
    expect(askedIn(asked[0]?.path ?? '').get('within')).toBe('Google');
  });

  it('opens to the addresses, and closes again', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    const google = await opener(/^Google/);

    await userEvent.click(google);

    expect(google).toHaveAttribute('aria-expanded', 'true');
    expect(
      await screen.findByRole('list', { name: 'Addresses Google sent visitors from' }),
    ).toBeInTheDocument();
    expect(screen.getByText('google.com')).toBeInTheDocument();
    expect(screen.getByText('com.google.android.googlequicksearchbox')).toBeInTheDocument();

    await userEvent.click(google);

    expect(google).toHaveAttribute('aria-expanded', 'false');
    expect(
      screen.queryByRole('list', { name: 'Addresses Google sent visitors from' }),
    ).not.toBeInTheDocument();
  });

  /** The row says which part of the screen it shows and hides, open or not. */
  it('names the part of the screen it opens', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();

    const google = await opener(/^Google/);
    const held = google.getAttribute('aria-controls') ?? '';

    expect(document.getElementById(held)).not.toBeNull();
  });

  /** Where a sender shared a page, the page is the address, quieter beside the site it is on. */
  it('shows the page a site shared beside the site it is on', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();
    await userEvent.click(await opener(/^news\.ycombinator\.com/));

    expect(await screen.findByText('/item')).toBeInTheDocument();
  });

  /**
   * Opening a row asks how the site's own visitors divide, and the shares add up to the site
   * rather than to the period, whose share is on the row above them.
   */
  it('takes each address’s share against the site’s own visitors', async () => {
    engineWithAll(KINDS, SITES);

    await showingSites();
    await userEvent.click(await opener(/^news\.ycombinator\.com/));

    const opened = await screen.findByRole('list', {
      name: 'Addresses news.ycombinator.com sent visitors from',
    });

    expect(within(opened).getByText('63%')).toBeInTheDocument();
    expect(within(opened).getByText('38%')).toBeInTheDocument();
  });

  it('steps through a site with more addresses than fit beneath it', async () => {
    engineWithAll(
      KINDS,
      [
        {
          source: 'spread.test',
          site: 'spread.test',
          visitors: 343,
          pageViews: 749,
          addresses: 14,
          onlyAddress: '',
          crawlers: false,
        },
      ],
      { 'spread.test': SPREAD },
    );

    await showingSites();
    await userEvent.click(await opener(/^spread\.test/));

    const more = await screen.findByRole('navigation', { name: 'More addresses from spread.test' });

    expect(within(more).getByText('1–10 of 14')).toBeInTheDocument();

    await userEvent.click(within(more).getByRole('button', { name: /next/i }));

    expect(await within(more).findByText('11–14 of 14')).toBeInTheDocument();
  });

  it('says so plainly when a site’s addresses cannot be read', async () => {
    engineDoing(async (path) => {
      const grouping = groupingIn(path);

      if (grouping === 'address') {
        return respondWith(503, {});
      }

      return respondWith(200, {
        from: FROM,
        to: TO,
        grouping,
        visitors: 500,
        totalSources: SITES.length,
        mostVisitors: 402,
        sources: grouping === 'site' ? SITES : KINDS,
      });
    });

    await showingSites();
    await userEvent.click(await opener(/^Google/));

    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });

  /** A position in one list means nothing in another. */
  it('returns to the top of the list when the views are swapped', async () => {
    engineWithAll(KINDS, MANY);

    await showingSites();

    await userEvent.click(await screen.findByRole('button', { name: /next/i }));
    expect(await screen.findByText('11–20 of 23')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('radio', { name: 'Overall' }));
    await userEvent.click(await screen.findByRole('radio', { name: 'Sites' }));

    expect(await screen.findByText('1–10 of 23')).toBeInTheDocument();
  });

  /** There is no third way of reading the card: a site's addresses are inside the site. */
  it('offers the overall shape and the sites, and nothing else', async () => {
    engineWithAll(KINDS, SITES);

    show();

    await screen.findByText('Search engines');

    expect(screen.getAllByRole('radio').map((choice) => choice.textContent)).toStrictEqual([
      'Overall',
      'Sites',
    ]);
  });
});

describe('opening the row of crawlers to who they were', () => {
  /** The headings the opened row is divided under, in the order they are shown. */
  function kindsShown(): string[] {
    return screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent ?? '');
  }

  it('asks who the crawlers were only once somebody opens their row', async () => {
    const engine = engineWithAll(CRAWLED, CRAWLED_SITES);

    await showingSites();
    await opener(/^Crawlers/);

    expect(engine.all().some((sent) => asksForCrawlers(sent.path))).toBe(false);

    await userEvent.click(await opener(/^Crawlers/));

    expect(await screen.findByText('Baiduspider · Baidu')).toBeInTheDocument();
    expect(engine.all().filter((sent) => asksForCrawlers(sent.path))).toHaveLength(1);
  });

  it('opens from the overall view as well as from the sites, and closes again', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();

    const crawlers = await opener(/^Crawlers/);

    await userEvent.click(crawlers);

    expect(crawlers).toHaveAttribute('aria-expanded', 'true');
    expect(await screen.findByRole('list', { name: 'Search engine crawlers' })).toBeInTheDocument();
    expect(document.getElementById(crawlers.getAttribute('aria-controls') ?? '')).not.toBeNull();

    await userEvent.click(crawlers);

    expect(crawlers).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('list', { name: 'Search engine crawlers' })).not.toBeInTheDocument();
  });

  /** Only the row of crawlers has anything to open to among the ways of arriving. */
  it('opens no other way of arriving', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();

    await opener(/^Crawlers/);

    expect(screen.getAllByRole('button', { expanded: false })).toHaveLength(1);
  });

  /**
   * Somebody looking for one kind finds it in the same place every time, and a crawler that only
   * says it is an AI one is never ahead of the ones that were confirmed, however many there were.
   */
  it('divides the crawlers into kinds, in one order whatever their sizes', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    await screen.findByRole('list', { name: 'Search engine crawlers' });

    expect(kindsShown()).toStrictEqual([
      'Search engine crawlers',
      'AI crawlers',
      "Say they're AI crawlers",
      'Other crawlers',
    ]);
  });

  it('says how many visitors each kind of crawler was', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const heading = await screen.findByRole('heading', { name: 'Search engine crawlers' });

    expect(heading.parentElement).toHaveTextContent('Search engine crawlers40 visitors');
  });

  it('names a confirmed crawler with the company that runs it', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const search = await screen.findByRole('list', { name: 'Search engine crawlers' });

    expect(within(search).getByText('Baiduspider · Baidu')).toBeInTheDocument();
    expect(within(search).getByText('Googlebot · Google')).toBeInTheDocument();
    expect(
      within(screen.getByRole('list', { name: 'AI crawlers' })).getByText('GPTBot · OpenAI'),
    ).toBeInTheDocument();
  });

  /** The name it gave is shown as what it said, beside its own kind and apart from the confirmed ones. */
  it('names a crawler nothing confirmed as not confirmed', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const claimed = await screen.findByRole('list', { name: "Say they're AI crawlers" });

    expect(claimed).toHaveTextContent('meta-webindexer · not confirmed');
    expect(within(claimed).getAllByRole('listitem')).toHaveLength(1);
  });

  it('names a confirmed crawler that gave no name by its company alone', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const others = await screen.findByRole('list', { name: 'Other crawlers' });

    expect(within(others).getByText('Google')).toBeInTheDocument();
  });

  it('says a crawler gave no name on the list rather than leaving its row blank', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const others = await screen.findByRole('list', { name: 'Other crawlers' });

    expect(within(others).getByText('Names not on our list')).toBeInTheDocument();
  });

  /** The shares add up to the row of crawlers, whose own share is stated on the row above them. */
  it('takes each crawler’s share against the crawlers’ own visitors', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    const claimed = await screen.findByRole('list', { name: "Say they're AI crawlers" });

    expect(within(claimed).getByText('43%')).toBeInTheDocument();
  });

  it('says so when there is nobody to list', async () => {
    engineWithAll(CRAWLED, CRAWLED_SITES, ADDRESSES, []);

    show();
    await userEvent.click(await opener(/^Crawlers/));

    expect(await screen.findByText('No crawlers to list for this period.')).toBeInTheDocument();
  });

  it('says so plainly when who the crawlers were cannot be read', async () => {
    engineDoing(async (path) =>
      asksForCrawlers(path)
        ? respondWith(503, {})
        : respondWith(200, {
            from: FROM,
            to: TO,
            grouping: 'kind',
            visitors: 825,
            totalSources: CRAWLED.length,
            mostVisitors: 402,
            sources: CRAWLED,
          }),
    );

    show();
    await userEvent.click(await opener(/^Crawlers/));

    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });
});

describe('moving through the whole list of sources', () => {
  it('says where in the list the reader is', async () => {
    engineWithAll(KINDS, MANY);

    await showingSites();

    expect(await screen.findByText('1–10 of 23')).toBeInTheDocument();
  });

  it('brings back the next sources, and then the ones after those', async () => {
    engineWithAll(KINDS, MANY);

    await showingSites();

    expect(await screen.findByText('1–10 of 23')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /next/i }));
    expect(await screen.findByText('11–20 of 23')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /next/i }));
    expect(await screen.findByText('21–23 of 23')).toBeInTheDocument();
  });

  /** The overall view is five rows and has nothing to page through. */
  it('shows no way through a list that already fits', async () => {
    engineWith(KINDS, 825);

    show();

    await screen.findByText('Search engines');

    expect(screen.queryByRole('button', { name: /next/i })).not.toBeInTheDocument();
  });
});
