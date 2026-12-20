import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

/**
 * What global setup put in the database, handed to the tests through a file.
 *
 * A file rather than environment variables so that a failing run can be looked at
 * afterwards: the key and the dates are the first thing worth knowing when a test says a
 * day had times on it that it should not have had.
 */
export interface Seed {
  /** The publishable key the demo harness needs in its query string. */
  readonly key: string;

  /** The day the salon is shut. Every service shows no times on it. */
  readonly closedDate: string;

  /** The day both chairs are out from 13:30. Mornings are bookable, afternoons are not. */
  readonly shortenedDate: string;
}

const path = fileURLToPath(new URL('./seed.json', import.meta.url));

export function readSeed(): Seed {
  try {
    return JSON.parse(readFileSync(path, 'utf8')) as Seed;
  } catch (cause) {
    throw new Error(
      `No seed at ${path}. Global setup writes it; run through "npm test" rather than calling Playwright on a single spec with --no-deps.`,
      { cause },
    );
  }
}

/** The harness page with a key in the query string, which is how it takes one. */
export function harness(seed: Seed, extra: Record<string, string> = {}): string {
  const query = new URLSearchParams({ key: seed.key, ...extra });
  return `/demo/?${query}`;
}
