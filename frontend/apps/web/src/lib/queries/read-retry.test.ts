import { describe, expect, it } from 'vitest';
import { ApiError } from '@/lib/api/problem';
import { MOST_READ_RETRIES, readRetryDelay, shouldRetryRead } from '@/lib/queries/read-retry';

/** A refusal with a status, an optional problem document and an optional wait. */
function refused(
  status: number,
  problem: object | null = { status },
  retryAfterMs: number | null = null,
) {
  return new ApiError(status, problem, `Answered ${status}.`, undefined, retryAfterMs);
}

describe('which questions are asked again', () => {
  it.each([
    ['the engine is busy', refused(503)],
    ['the dashboard could not reach the engine', refused(502)],
    ['the engine took too long to start answering', refused(504)],
    ['the answer was lost before the engine could describe it', refused(500, null)],
    ['nothing answered at all', refused(0, null)],
  ])('asks again when %s', (_, error) => {
    expect(shouldRetryRead(0, error)).toBe(true);
    expect(shouldRetryRead(MOST_READ_RETRIES - 1, error)).toBe(true);
  });

  it('stops asking once it has asked again as often as it may', () => {
    expect(shouldRetryRead(MOST_READ_RETRIES, refused(503))).toBe(false);
  });

  it.each([400, 401, 403, 404, 409, 429])(
    'never asks again when the answer was a refusal (%i)',
    (status) => {
      expect(shouldRetryRead(0, refused(status))).toBe(false);
    },
  );

  it('never asks again when the engine itself described a failure', () => {
    expect(shouldRetryRead(0, refused(500, { title: 'Internal Server Error', status: 500 }))).toBe(
      false,
    );
  });

  it('never asks again after a failure that is not an answer from the engine', () => {
    expect(shouldRetryRead(0, new TypeError('x is undefined'))).toBe(false);
  });
});

describe('how long it waits before asking again', () => {
  it('waits as long as the engine asked', () => {
    expect(readRetryDelay(0, refused(503, { status: 503 }, 5_000))).toBe(5_000);
  });

  it('never waits longer than ten seconds, whatever the engine asked', () => {
    expect(readRetryDelay(0, refused(503, { status: 503 }, 120_000))).toBe(10_000);
  });

  it('waits two seconds and then four when the engine named no wait', () => {
    expect(readRetryDelay(0, refused(502, null))).toBe(2_000);
    expect(readRetryDelay(1, refused(502, null))).toBe(4_000);
  });
});
