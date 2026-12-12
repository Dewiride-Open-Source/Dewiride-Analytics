import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SiteAiCrawlers } from '@/components/dashboard/site-ai-crawlers';
import type { Site } from '@/lib/api/schemas';
import { softened } from '@/lib/charts/ring';
import { engineDoing, respondWith } from '@/test/engine';
import { drawn, PALETTE } from '@/test/drawing';
import { renderScreen } from '@/test/harness';

/**
 * Stands in for the drawing surface, so that what the picture would be told to draw can be read as
 * an object rather than looked for among pixels on a canvas.
 */
vi.mock('@/components/charts/chart', async () => ({ ...(await import('@/test/drawing')) }));

afterEach(() => {
  vi.unstubAllGlobals();
});

const SITE: Site = {
  id: '01a013fa-49d6-77be-b65d-20ec86e9df78',
  domain: 'example.com',
  displayName: 'My Blog',
  timeZoneId: 'Etc/UTC',
  role: 'owner',
};

const FROM = '2026-08-11T00:00:00+00:00';
const TO = '2026-08-18T00:00:00+00:00';
const WINDOW = { from: FROM, to: TO };
const CUT = { granularity: 'day', manyDays: true, manyYears: false } as const;

const BUCKETS = Array.from({ length: 7 }, (_, day) => `2026-08-${String(11 + day)}T00:00:00+00:00`);

/** The week, day by day: the confirmed visits and, apart from them, the claimed. */
const SERIES = {
  from: FROM,
  to: TO,
  granularity: 'day',
  completeTo: TO,
  buckets: BUCKETS,
  groups: [
    {
      category: 'likely-human',
      sessions: [40, 41, 38, 50, 44, 39, 42],
      pageViews: [80, 82, 76, 100, 88, 78, 84],
    },
    {
      category: 'known-ai-crawler',
      sessions: [4, 3, 5, 2, 4, 3, 3],
      pageViews: [9, 7, 12, 5, 9, 6, 7],
    },
    {
      category: 'suspected-ai-crawler',
      sessions: [1, 2, 0, 1, 1, 0, 0],
      pageViews: [1, 2, 0, 1, 1, 0, 0],
    },
  ],
};

/**
 * Two companies, one of which sent two of its crawlers, and a name nothing confirmed — the name of
 * one of those very crawlers, which is exactly the case that must never be put under the company.
 */
const CRAWLERS = {
  from: FROM,
  to: TO,
  companies: [
    {
      name: 'OpenAI',
      visits: 16,
      pageViews: 37,
      crawlers: [
        { name: 'GPTBot', purpose: 'ai-training', visits: 12, pageViews: 30 },
        { name: 'OAI-SearchBot', purpose: 'ai-search', visits: 4, pageViews: 7 },
      ],
    },
    {
      name: 'Anthropic',
      visits: 8,
      pageViews: 18,
      crawlers: [{ name: 'ClaudeBot', purpose: 'ai-training', visits: 8, pageViews: 18 }],
    },
  ],
  unconfirmed: {
    visits: 5,
    pageViews: 5,
    names: [{ name: 'GPTBot', purpose: 'ai-training', visits: 5, pageViews: 5 }],
  },
};

const NONE = {
  from: FROM,
  to: TO,
  companies: [],
  unconfirmed: { visits: 0, pageViews: 0, names: [] },
};

function engineWith(crawlers: unknown) {
  return engineDoing(async (path) =>
    path.includes('/traffic/series') ? respondWith(200, SERIES) : respondWith(200, crawlers),
  );
}

function show(onShowKeys = vi.fn()) {
  return renderScreen(
    <SiteAiCrawlers site={SITE} window={WINDOW} cut={CUT} onShowKeys={onShowKeys} />,
  );
}

describe('the AI companies card', () => {
  it('names each company beside the visits it confirmed, and keeps the names nothing confirmed apart', async () => {
    engineWith(CRAWLERS);

    show();

    expect(await screen.findByRole('heading', { name: 'AI companies' })).toBeInTheDocument();
    expect(screen.getByText('29 visits from AI crawlers')).toBeInTheDocument();

    const confirmed = within(screen.getAllByRole('list')[0] as HTMLElement);

    expect(confirmed.getByText('OpenAI')).toBeInTheDocument();
    expect(confirmed.getByText('2 crawlers')).toBeInTheDocument();
    expect(confirmed.getByText('Anthropic')).toBeInTheDocument();
    expect(confirmed.getByText('ClaudeBot · Trains AI models')).toBeInTheDocument();

    expect(screen.getByRole('heading', { name: 'Not confirmed' })).toBeInTheDocument();
    expect(
      screen.getByText("These visits gave an AI crawler's name, but nothing confirmed it."),
    ).toBeInTheDocument();

    const claimed = within(screen.getAllByRole('list').at(-1) as HTMLElement);

    expect(claimed.getByText('GPTBot')).toBeInTheDocument();
    expect(claimed.queryByText(/OpenAI/)).not.toBeInTheDocument();
  });

  it('opens a company to its crawlers, each with what it is for', async () => {
    engineWith(CRAWLERS);

    show();

    const company = await screen.findByRole('button', { name: /OpenAI/ });

    expect(company).toHaveAttribute('aria-expanded', 'false');

    await userEvent.click(company);

    expect(company).toHaveAttribute('aria-expanded', 'true');

    const crawlers = within(screen.getByRole('list', { name: "OpenAI's crawlers" }));

    expect(crawlers.getByText('GPTBot')).toBeInTheDocument();
    expect(crawlers.getByText('Trains AI models')).toBeInTheDocument();
    expect(crawlers.getByText('OAI-SearchBot')).toBeInTheDocument();
    expect(crawlers.getByText('Builds AI search results')).toBeInTheDocument();
    expect(crawlers.getByText('75%')).toBeInTheDocument();
  });

  it('does not open a company that sent one crawler', async () => {
    engineWith(CRAWLERS);

    show();

    await screen.findByRole('heading', { name: 'AI companies' });

    expect(screen.queryByRole('button', { name: /Anthropic/ })).not.toBeInTheDocument();
  });

  it('draws the confirmed and the claimed apart, day by day, with the figures as a table', async () => {
    engineWith(CRAWLERS);

    show();

    await screen.findByRole('img', { name: /Visits from AI crawlers to My Blog/ });

    const series = drawn.options.get(
      'Visits from AI crawlers to My Blog over the chosen period, confirmed and not confirmed.',
    )?.series as readonly Record<string, unknown>[];

    expect(series.map((band) => band.name)).toStrictEqual(['Confirmed', 'Not confirmed']);
    expect(series[0]?.data).toStrictEqual([4, 3, 5, 2, 4, 3, 3]);
    expect(series[1]?.data).toStrictEqual([1, 2, 0, 1, 1, 0, 0]);
    expect(series[0]?.itemStyle).toStrictEqual({ color: PALETTE.tones.automation });
    expect(series[1]?.itemStyle).toStrictEqual({ color: softened(PALETTE.tones.automation) });

    const table = screen.getByRole('table');

    expect(
      within(table).getByRole('columnheader', { name: 'All AI crawlers' }),
    ).toBeInTheDocument();
    expect(within(table).getAllByRole('row')[1]).toHaveTextContent('541');
  });

  it('names a confirmed crawler that gave no name for what it is for', async () => {
    engineWith({
      ...NONE,
      companies: [
        {
          name: 'Amazon',
          visits: 2,
          pageViews: 3,
          crawlers: [{ name: '', purpose: 'ai-training', visits: 2, pageViews: 3 }],
        },
      ],
    });

    show();

    expect(await screen.findByText("Didn't give its name · Trains AI models")).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Not confirmed' })).not.toBeInTheDocument();
  });

  it('says so where no company confirmed any visit', async () => {
    engineWith({ ...NONE, unconfirmed: CRAWLERS.unconfirmed });

    show();

    expect(
      await screen.findByText("No AI company confirmed any of this period's visits as its own."),
    ).toBeInTheDocument();
    expect(screen.getByText('5 visits from AI crawlers')).toBeInTheDocument();
  });

  it('offers reporting from the website’s own server where no AI crawler came', async () => {
    const onShowKeys = vi.fn();

    engineWith(NONE);

    show(onShowKeys);

    expect(
      await screen.findByRole('heading', { name: 'No AI crawlers in this period' }),
    ).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Report from your server' }));

    expect(onShowKeys).toHaveBeenCalledOnce();
  });

  it('says what went wrong where the engine could not answer', async () => {
    engineDoing(async () =>
      respondWith(500, { status: 500, title: 'The engine is having trouble.' }),
    );

    show();

    expect(await screen.findByText('Something went wrong')).toBeInTheDocument();
  });
});
