/**
 * A refusal from the engine, and the one exception every call in this layer throws.
 *
 * Screens never read a status code directly. They ask this object the question they actually care
 * about — was this refused because nobody is signed in, because the details were wrong, because
 * too many attempts have been made — so that the mapping from a number to a meaning is written
 * once here rather than repeated in every component.
 */
export class ApiError extends Error {
  /**
   * The status the engine answered with, or zero when the engine could not be reached at all.
   */
  readonly status: number;

  /** Whatever detail came back with the refusal, when it came back in a shape we understand. */
  readonly problem: ProblemDocument | null;

  /** How long the engine asked to be left before it is asked again, when it said. */
  readonly retryAfterMs: number | null;

  constructor(
    status: number,
    problem: ProblemDocument | null,
    message: string,
    cause?: unknown,
    retryAfterMs: number | null = null,
  ) {
    super(message, cause === undefined ? undefined : { cause });
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
    this.retryAfterMs = retryAfterMs;
  }

  /** The engine never answered. Nothing can be said about whether the request took effect. */
  get unreachable(): boolean {
    return this.status === 0;
  }

  /**
   * The engine had too much to answer at once and asked to be asked again shortly. Nothing was
   * wrong with the question.
   *
   * A refusal that names its reason is that reason instead, whatever its status: a service the
   * engine depends on being unavailable has a sentence of its own, and is not asked again unbidden.
   */
  get busy(): boolean {
    return this.status === 503 && this.reasons.length === 0;
  }

  /**
   * The answer was lost on its way back from the engine: it was starting up, or the connection to
   * it dropped. The dashboard's own server says so with a gateway status, or with a bare failure
   * that carries none of the engine's problem documents, which every refusal of the engine's own
   * does.
   */
  get restarting(): boolean {
    return (
      this.status === 502 || this.status === 504 || (this.status === 500 && this.problem === null)
    );
  }

  /**
   * The same question asked again shortly could well be answered: the answer said "not now" rather
   * than "no".
   */
  get transient(): boolean {
    return this.unreachable || this.busy || this.restarting;
  }

  /** Nobody is signed in, or the details offered were not accepted. */
  get unauthorised(): boolean {
    return this.status === 401;
  }

  /**
   * What was asked about is not there to be read: it does not exist, or it is not anything the
   * caller may see. The engine answers both alike, so that a refusal never says which.
   */
  get missing(): boolean {
    return this.status === 404;
  }

  /**
   * What was asked for has already happened — the install is claimed, the account is already
   * closed or already open — so asking again cannot change anything.
   */
  get alreadyDone(): boolean {
    return this.status === 409;
  }

  /** The caller has used up its allowance and should wait. */
  get throttled(): boolean {
    return this.status === 429;
  }

  /** The individual reasons a submission was refused, when the engine listed them. */
  get reasons(): readonly ProblemReason[] {
    return this.problem?.problems ?? [];
  }
}

/**
 * The refusal document the engine sends, reduced to the parts a screen can use.
 *
 * Anything else it carries — the type, the trace identifier — belongs in a log, not on a screen.
 */
export interface ProblemDocument {
  readonly title?: string;
  readonly detail?: string;
  readonly status?: number;
  readonly problems?: readonly ProblemReason[];
}

/** One named reason a submission was refused. */
export interface ProblemReason {
  readonly code: string;
  readonly description: string;
}

/**
 * Reads a refusal document, accepting that there may not be one.
 *
 * A refusal with an unreadable body is still a refusal, and losing the status because the body
 * was empty would turn a clear answer into an unexplained failure.
 */
export async function readProblem(response: Response): Promise<ProblemDocument | null> {
  try {
    const body: unknown = await response.json();

    return isProblemDocument(body) ? body : null;
  } catch {
    return null;
  }
}

function isProblemDocument(value: unknown): value is ProblemDocument {
  return typeof value === 'object' && value !== null;
}
