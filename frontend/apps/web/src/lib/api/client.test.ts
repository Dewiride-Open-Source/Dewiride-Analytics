import { afterEach, describe, expect, it, vi } from 'vitest';
import { z } from 'zod';
import { discardResource, readResource, retryAfterMs, submitResource } from '@/lib/api/client';
import { ApiError } from '@/lib/api/problem';
import {
  engineAnswering,
  engineDoing,
  engineStopped,
  respondWith,
  respondWithRubbish,
} from '@/test/engine';

const shape = z.object({ name: z.string() });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('reading from the engine', () => {
  it('returns the answer once it matches the shape expected', async () => {
    engineAnswering(200, { name: 'example.com' });

    await expect(readResource('/api/thing', shape)).resolves.toEqual({ name: 'example.com' });
  });

  it('refuses an answer of the wrong shape rather than passing it on', async () => {
    engineAnswering(200, { name: 42 });

    await expect(readResource('/api/thing', shape)).rejects.toBeInstanceOf(ApiError);
  });

  it('reports an engine that never answered as unreachable', async () => {
    engineStopped();

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({
      status: 0,
      unreachable: true,
    });
  });

  it('carries a refusal through with everything the engine said about it', async () => {
    engineAnswering(400, {
      title: 'Those details cannot be used.',
      problems: [{ code: 'PasswordTooShort', description: 'Too short.' }],
    });

    const failure = await readResource('/api/thing', shape).catch((error: unknown) => error);

    expect(failure).toBeInstanceOf(ApiError);
    expect((failure as ApiError).status).toBe(400);
    expect((failure as ApiError).reasons).toEqual([
      { code: 'PasswordTooShort', description: 'Too short.' },
    ]);
  });

  it('still reports a refusal whose body cannot be read', async () => {
    engineDoing(async () => respondWithRubbish(500));

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({ status: 500 });
  });

  it('knows a refusal saying there is nothing there, and no other refusal for one', async () => {
    engineAnswering(404, { title: 'Not Found', status: 404 });

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({ missing: true });

    for (const status of [400, 401, 409, 500]) {
      engineAnswering(status, { status });

      await expect(readResource('/api/thing', shape)).rejects.toMatchObject({ missing: false });
    }
  });

  it('knows a busy engine, and carries how long it asked to be left', async () => {
    engineDoing(async () =>
      respondWith(503, { title: 'Busy', status: 503 }, { 'Retry-After': '5' }),
    );

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({
      busy: true,
      transient: true,
      retryAfterMs: 5_000,
    });
  });

  it('reads a refusal naming its own reason as that reason, not as a busy engine', async () => {
    engineAnswering(503, {
      title: 'The payment pages could not be opened.',
      status: 503,
      problems: [{ code: 'PaymentProcessorFailed', description: 'Try again in a few minutes.' }],
    });

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({
      busy: false,
      transient: false,
    });
  });

  it('knows an answer lost on its way back from the engine from a failure the engine described', async () => {
    engineDoing(async () => respondWithRubbish(500));

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({
      restarting: true,
      transient: true,
    });

    engineAnswering(500, { title: 'Internal Server Error', status: 500 });

    await expect(readResource('/api/thing', shape)).rejects.toMatchObject({
      restarting: false,
      transient: false,
    });
  });

  it('hands the screen its own signal, so a question nobody waits for is abandoned', async () => {
    const engine = engineAnswering(200, { name: 'example.com' });
    const screen = new AbortController();

    await readResource('/api/thing', shape, screen.signal);

    expect(engine.first().init.signal).toBe(screen.signal);
  });

  it('passes an abandoned question on as abandoned rather than as an engine out of reach', async () => {
    const screen = new AbortController();
    const abandoned = new DOMException('The operation was aborted.', 'AbortError');

    engineDoing(() => {
      screen.abort();

      throw abandoned;
    });

    await expect(readResource('/api/thing', shape, screen.signal)).rejects.toBe(abandoned);
  });
});

describe('how long the engine asked to be left', () => {
  const now = Date.parse('2026-12-16T05:00:00Z');

  it('reads a number of seconds', () => {
    expect(retryAfterMs('5', now)).toBe(5_000);
    expect(retryAfterMs('0', now)).toBe(0);
  });

  it('reads the moment to ask again', () => {
    expect(retryAfterMs('Wed, 16 Dec 2026 05:00:07 GMT', now)).toBe(7_000);
    expect(retryAfterMs('Wed, 16 Dec 2026 04:59:00 GMT', now)).toBe(0);
  });

  it('reads nothing from a header that is missing, empty or not one', () => {
    expect(retryAfterMs(null, now)).toBeNull();
    expect(retryAfterMs('', now)).toBeNull();
    expect(retryAfterMs('-3', now)).toBeNull();
    expect(retryAfterMs('soon', now)).toBeNull();
  });
});

describe('submitting to the engine', () => {
  it('sends the proof of origin and the body together', async () => {
    const engine = engineAnswering(200, { name: 'ok' });

    await submitResource('/api/session', 'POST', 'proof-value', shape, { a: 1 });

    expect(engine.first().path).toBe('/api/session');
    expect(engine.first().init.method).toBe('POST');
    expect(engine.first().init.credentials).toBe('same-origin');
    expect(engine.header('X-Csrf-Token')).toBe('proof-value');
    expect(engine.header('content-type')).toBe('application/json');
    expect(engine.body()).toEqual({ a: 1 });
  });

  it('sends no body and declares no content type when there is nothing to send', async () => {
    const engine = engineAnswering(200, { name: 'ok' });

    await submitResource('/api/session', 'DELETE', 'proof-value', shape);

    expect(engine.first().init.body).toBeUndefined();
    expect(engine.header('content-type')).toBeUndefined();
  });
});

describe('submitting something the engine answers with nothing', () => {
  /**
   * The answer that means it worked has an empty body. Reading one as though it held something
   * would turn every success into a failure.
   */
  it('accepts an empty answer as success', async () => {
    const engine = engineDoing(async () => respondWithRubbish(204));

    await expect(discardResource('/api/thing/1', 'DELETE', 'proof-value')).resolves.toBeUndefined();

    expect(engine.first().init.method).toBe('DELETE');
    expect(engine.header('X-Csrf-Token')).toBe('proof-value');
  });

  it('reports a refusal in the same way as everything else', async () => {
    engineDoing(async () => respondWith(403, { title: 'Not allowed' }));

    const failure = await discardResource('/api/thing/1', 'DELETE', 'proof-value').catch(
      (error: unknown) => error,
    );

    expect(failure).toBeInstanceOf(ApiError);
    expect((failure as ApiError).status).toBe(403);
    expect((failure as ApiError).message).toBe('Not allowed');
  });
});
