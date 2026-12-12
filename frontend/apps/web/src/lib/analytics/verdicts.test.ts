import { describe, expect, it } from 'vitest';
import { TONE_FILLS } from '@/components/dashboard/verdict-badge';
import {
  byWeight,
  CATEGORY_TONES,
  listedAs,
  namedAs,
  reasonKey,
  reasonValues,
  TONE_ORDER,
  TONE_TOKENS,
  tonesIn,
} from '@/lib/analytics/verdicts';
import type {
  EvidenceStrength,
  SignalDirection,
  TrafficCategory,
  VisitReason,
} from '@/lib/api/schemas';

describe('the colour a verdict is shown in', () => {
  /**
   * Which token a tone is stated once, and again as a class name because the styling engine
   * cannot see a name worked out while the page is running. This is what stops the second copy
   * drifting from the first and leaving a chart drawn in one colour beside a pill in another.
   */
  it('is the same colour on a chart as it is on a pill', () => {
    for (const tone of TONE_ORDER) {
      expect(TONE_FILLS[tone]).toBe(`bg-${TONE_TOKENS[tone].replace('--', '')}`);
    }
  });

  it('covers every meaning a category can carry, and nothing else', () => {
    expect(new Set(TONE_ORDER)).toStrictEqual(new Set(Object.values(CATEGORY_TONES)));
    expect(Object.keys(TONE_TOKENS).sort()).toStrictEqual([...TONE_ORDER].sort());
  });
});

function reason(
  code: string,
  values: Record<string, string> = {},
  weight = 50,
  direction: SignalDirection = 'toward-automation',
): VisitReason {
  return { code, direction, weight, values };
}

describe('choosing an observation a sentence', () => {
  it('picks the sentence written for what the crawler said it was for', () => {
    const found = reasonKey(
      reason('identity.declared_crawler', {
        operator: 'OpenAI',
        token: 'GPTBot',
        purpose: 'ai-training',
      }),
    );

    expect(found).toBe('identity.declared_crawler.aiTraining');
  });

  it('falls back to the plainest sentence when no purpose was stated', () => {
    expect(reasonKey(reason('identity.declared_crawler', { token: 'SomeBot' }))).toBe(
      'identity.declared_crawler.unstated',
    );
  });

  it('picks the sentence written for the kind of tool that named itself', () => {
    expect(reasonKey(reason('identity.declared_tool', { kind: 'headless-browser' }))).toBe(
      'identity.declared_tool.headlessBrowser',
    );
  });

  it('has somewhere to go when a later release names a kind this one has never heard of', () => {
    expect(reasonKey(reason('identity.declared_tool', { kind: 'quantum-fetcher' }))).toBe(
      'identity.declared_tool.other',
    );
  });

  it('says a short read in seconds, which is how anybody would say it', () => {
    expect(reasonKey(reason('engagement.read_time', { seconds: '40' }))).toBe(
      'engagement.read_time.seconds',
    );
  });

  it('says a long read in minutes rather than in two hundred seconds', () => {
    expect(reasonKey(reason('engagement.read_time', { seconds: '212' }))).toBe(
      'engagement.read_time.minutes',
    );
  });

  it('says pages left open for a short while in seconds', () => {
    expect(reasonKey(reason('engagement.left_open', { seconds: '15' }, 20))).toBe(
      'engagement.left_open.seconds',
    );
  });

  it('says pages left open for a long while in minutes', () => {
    expect(reasonKey(reason('engagement.left_open', { seconds: '1485' }, 20))).toBe(
      'engagement.left_open.minutes',
    );
  });

  it('says a wait cut short in one sentence however long the wait took', () => {
    expect(reasonKey(reason('automation.wait_cut_short', { seconds: '2' }, 75))).toBe(
      'automation.wait_cut_short',
    );
  });

  it('uses the observation itself for everything that reads the same however it happened', () => {
    expect(reasonKey(reason('engagement.pointer_used'))).toBe('engagement.pointer_used');
  });

  it('picks the sentence written for the kind of site that sent the visit', () => {
    const sent = (kind: string) =>
      reasonKey(reason('arrival.from_another_site', { kind }, 20, 'toward-human'));

    expect(sent('search')).toBe('arrival.from_another_site.search');
    expect(sent('assistant')).toBe('arrival.from_another_site.assistant');
    expect(sent('social')).toBe('arrival.from_another_site.social');
    expect(sent('link')).toBe('arrival.from_another_site.link');
  });

  it('reads a kind of sender a later release adds as an ordinary link until it has words', () => {
    expect(
      reasonKey(reason('arrival.from_another_site', { kind: 'newsletter' }, 20, 'toward-human')),
    ).toBe('arrival.from_another_site.link');
  });
});

describe('the values a sentence counts with', () => {
  it('hands back counted values as numbers, so a sentence can say one page or two', () => {
    const found = reasonValues(
      reason('retrieval.rate', { pageCount: '120', seconds: '30', perMinute: '240' }),
    );

    expect(found).toEqual({ pageCount: 120, seconds: 30, perMinute: 240 });
  });

  it('hands back the height of a window as a number, so a sentence can group its digits', () => {
    expect(reasonValues(reason('browser.oversized_window', { height: '3000' }))).toEqual({
      height: 3000,
    });
  });

  it('offers a length of time in minutes as well, so a sentence can use either', () => {
    expect(reasonValues(reason('engagement.read_time', { seconds: '212' }))).toEqual({
      seconds: 212,
      minutes: 4,
    });
  });

  it('offers no minutes for a stretch too short to be worth rounding', () => {
    expect(reasonValues(reason('engagement.read_time', { seconds: '40' }))).toEqual({
      seconds: 40,
    });
  });

  it('leaves everything else exactly as it arrived', () => {
    const found = reasonValues(
      reason('identity.declared_crawler', { operator: 'OpenAI', token: 'GPTBot' }),
    );

    expect(found).toEqual({ operator: 'OpenAI', token: 'GPTBot' });
  });

  it('leaves a counted value alone when it did not arrive as a whole number', () => {
    expect(reasonValues(reason('retrieval.rate', { pageCount: 'lots' }))).toEqual({
      pageCount: 'lots',
    });
  });
});

describe('the order observations are read in', () => {
  it('puts what counted most first', () => {
    const ordered = byWeight([reason('a', {}, 20), reason('b', {}, 85), reason('c', {}, 50)]);

    expect(ordered.map((found) => found.code)).toEqual(['b', 'c', 'a']);
  });

  it('leaves the list it was given untouched', () => {
    const given = [reason('a', {}, 20), reason('b', {}, 85)];

    byWeight(given);

    expect(given.map((found) => found.code)).toEqual(['a', 'b']);
  });
});

describe('the name a crawler is called on a row', () => {
  const CONFIRMED = reason(
    'identity.confirmed_crawler',
    { operator: 'Google', purpose: 'search-index' },
    100,
  );

  it('names a crawler and its company once the company vouched for the address', () => {
    const found = namedAs([
      CONFIRMED,
      reason(
        'identity.declared_crawler',
        { operator: 'Google', token: 'Googlebot', purpose: 'search-index' },
        70,
      ),
    ]);

    expect(found).toStrictEqual({ confirmed: true, crawler: 'Googlebot', operator: 'Google' });
  });

  it('names the company alone where a confirmed crawler declared no name this product knows', () => {
    expect(namedAs([CONFIRMED])).toStrictEqual({
      confirmed: true,
      crawler: null,
      operator: 'Google',
    });
  });

  /**
   * The name a crawler claimed is the catalogue's own spelling, so it is shown, as a claim — and the
   * company the catalogue files it under is not, however plainly the name belongs to one.
   */
  it('names a claim nobody confirmed as a claim, without the company it names', () => {
    const found = namedAs([
      reason('identity.declared_crawler', {
        operator: 'OpenAI',
        token: 'GPTBot',
        purpose: 'ai-training',
      }),
      reason('identity.unverified_claim', {}, 0, 'neutral'),
    ]);

    expect(found).toStrictEqual({ confirmed: false, crawler: 'GPTBot' });
  });

  it('names nothing where nothing was said', () => {
    expect(namedAs([])).toBeNull();
  });
});

describe('the name a crawler is called on a list', () => {
  it('names a crawler by its company wherever a company is named, since only a confirmation names one', () => {
    expect(listedAs('Baiduspider', 'Baidu')).toStrictEqual({
      confirmed: true,
      crawler: 'Baiduspider',
      operator: 'Baidu',
    });
    expect(listedAs('', 'Google')).toStrictEqual({
      confirmed: true,
      crawler: null,
      operator: 'Google',
    });
  });

  it('names a crawler with no company as a claim', () => {
    expect(listedAs('meta-webindexer', '')).toStrictEqual({
      confirmed: false,
      crawler: 'meta-webindexer',
    });
  });

  it('names nothing for a crawler that gave no name this product knows', () => {
    expect(listedAs('', '')).toBeNull();
  });
});

describe('the tone a category is shown in', () => {
  it('separates the people a website is for from everything else', () => {
    expect(CATEGORY_TONES['likely-human']).toBe('people');
    expect(CATEGORY_TONES['generic-web-crawler']).toBe('automation');
    expect(CATEGORY_TONES['security-scanner']).toBe('unwanted');
    expect(CATEGORY_TONES.unknown).toBe('unclear');
  });

  it('never lets a crawler that says it is an AI one be read as a person', () => {
    expect(CATEGORY_TONES['suspected-ai-crawler']).not.toBe('people');
    expect(CATEGORY_TONES['known-ai-crawler']).not.toBe('people');
  });
});

describe('how a period divides between the four tones', () => {
  const GROUPS = [
    group('likely-human', 'moderate', 6),
    group('known-search-crawler', 'strong', 3),
    group('known-ai-crawler', 'strong', 2),
    group('suspected-ai-crawler', 'weak', 1),
    group('unknown', 'weak', 4),
  ];

  it('adds up every category that shares a tone', () => {
    expect(tonesIn(GROUPS)).toStrictEqual([
      { tone: 'people', sessions: 6 },
      { tone: 'automation', sessions: 6 },
      { tone: 'unclear', sessions: 4 },
    ]);
  });

  /**
   * A website nobody has scraped shows no red anywhere: not a slice on the ring, and not a name
   * for one in the list beside it.
   */
  it('leaves out a tone the period never held', () => {
    expect(tonesIn(GROUPS).map((portion) => portion.tone)).not.toContain('unwanted');
  });

  /** The people a website is for come first, wherever they happen to fall in the answer. */
  it('reads in the same order everywhere else does', () => {
    const found = tonesIn([group('unknown', 'weak', 4), group('likely-human', 'strong', 1)]);

    expect(found.map((portion) => portion.tone)).toStrictEqual(['people', 'unclear']);
  });

  it('has nothing to divide when nothing has been judged', () => {
    expect(tonesIn([])).toStrictEqual([]);
  });
});

function group(category: TrafficCategory, strength: EvidenceStrength, sessions: number) {
  return { category, strength, sessions, pageViews: sessions * 3 };
}
