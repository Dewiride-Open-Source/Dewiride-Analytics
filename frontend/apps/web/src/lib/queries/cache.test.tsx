import { QueryClientProvider, useQuery } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { z } from 'zod';
import { readResource } from '@/lib/api/client';
import { createQueryCache } from '@/lib/queries/cache';
import { engineAnswering, engineDoing, respondWith } from '@/test/engine';

const shape = z.object({ name: z.string() });

afterEach(() => {
  vi.unstubAllGlobals();
});

/** A card that asks one question and says what came of it. */
function Card() {
  const answer = useQuery({
    queryKey: ['thing'],
    queryFn: ({ signal }) => readResource('/api/thing', shape, signal),
  });

  if (answer.isError) {
    return <p>failed</p>;
  }

  return <p>{answer.data?.name ?? 'loading'}</p>;
}

function renderCard() {
  return render(
    <QueryClientProvider client={createQueryCache()}>
      <Card />
    </QueryClientProvider>,
  );
}

describe('the cache every screen keeps its answers in', () => {
  it('asks again when the engine was busy, and shows the answer instead of a failure', async () => {
    let asked = 0;

    engineDoing(async () => {
      asked += 1;

      return asked === 1
        ? respondWith(503, { title: 'Busy', status: 503 }, { 'Retry-After': '0' })
        : respondWith(200, { name: 'example.com' });
    });

    renderCard();

    expect(await screen.findByText('example.com')).toBeInTheDocument();
    expect(asked).toBe(2);
  });

  it('shows a refusal at once, without asking again', async () => {
    const engine = engineAnswering(404, { title: 'Not Found', status: 404 });

    renderCard();

    expect(await screen.findByText('failed')).toBeInTheDocument();
    expect(engine.count).toBe(1);
  });

  it('gives up after asking twice more, so a store that stays busy still says so', async () => {
    const engine = engineDoing(async () =>
      respondWith(503, { title: 'Busy', status: 503 }, { 'Retry-After': '0' }),
    );

    renderCard();

    expect(await screen.findByText('failed')).toBeInTheDocument();
    expect(engine.count).toBe(3);
  });
});
