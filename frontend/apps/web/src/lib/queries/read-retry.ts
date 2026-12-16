import { ApiError } from '@/lib/api/problem';

/**
 * When a question this dashboard asked is asked again, and how long it waits first.
 *
 * A screen opening a long range asks a dozen or more questions at once. When the engine has more
 * to answer than it has room for it says so — "busy, ask again shortly" — and a card that turned red
 * at that would be showing a failure where there is only a queue. So a question the engine answered
 * with "not now" is asked again, quietly, while its card goes on loading; a question it answered
 * with "no" — not signed in, not there, refused — is shown at once, because asking again would only
 * delay the moment somebody finds out.
 */

/** How many times a question is asked again after the first answer said "not now". */
export const MOST_READ_RETRIES = 2;

/** The wait before the first retry when the engine named none. */
const FIRST_WAIT_MS = 2_000;

/** The wait before every later retry when the engine named none. */
const LATER_WAIT_MS = 4_000;

/** The longest a retry waits, whatever the engine asked for. */
const LONGEST_WAIT_MS = 10_000;

/**
 * Whether a question that failed is worth asking again.
 *
 * @param failureCount How many times it has failed before this failure.
 * @param error What this failure was.
 */
export function shouldRetryRead(failureCount: number, error: unknown): boolean {
  return failureCount < MOST_READ_RETRIES && error instanceof ApiError && error.transient;
}

/**
 * How long to wait before asking again: as long as the engine asked, up to a limit, and otherwise a
 * little longer each time.
 *
 * @param failureCount How many times it has failed before this failure.
 * @param error What this failure was.
 */
export function readRetryDelay(failureCount: number, error: unknown): number {
  const asked = error instanceof ApiError ? error.retryAfterMs : null;

  if (asked !== null) {
    return Math.min(asked, LONGEST_WAIT_MS);
  }

  return failureCount === 0 ? FIRST_WAIT_MS : LATER_WAIT_MS;
}
