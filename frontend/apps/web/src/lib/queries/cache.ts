import { QueryClient } from '@tanstack/react-query';
import { readRetryDelay, shouldRetryRead } from './read-retry';

/**
 * Builds the cache one visitor's screens keep their answers in.
 *
 * A question is asked again only when the answer was "not now" — the engine busy, or out of reach
 * for a moment — and never when it was "no". Changes are never asked again: their default leaves
 * them alone, because repeating one could do it twice.
 */
export function createQueryCache(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: shouldRetryRead,
        retryDelay: readRetryDelay,
        refetchOnWindowFocus: false,
        staleTime: 30_000,
      },
    },
  });
}
