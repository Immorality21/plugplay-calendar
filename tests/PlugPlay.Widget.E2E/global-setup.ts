import { execFileSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

import type { Seed } from './seed';

const root = fileURLToPath(new URL('../../', import.meta.url));
const api = 'src/PlugPlay.Api';

/**
 * Brings up the stack the widget needs and puts one salon in it.
 *
 * The suite owns all of this rather than expecting a developer to have followed the
 * quickstart first: a test that passes only on a machine someone prepared by hand is not
 * cover, it is a reminder to go and check manually.
 */
async function globalSetup(): Promise<void> {
  run('docker', ['compose', 'up', '-d', '--wait']);

  // --no-build, and not because it is faster. By the time this runs the API server is up and
  // holding its own output assembly open, so a build here would fail on a file lock the
  // moment any source file had changed. The server's own start is what compiles the project.
  //
  // --fresh, because a stale salon carries bookings from earlier runs and its time off sits
  // on dates that have since gone past.
  const output = run('dotnet', ['run', '--project', api, '--no-build', '--', '--seed', '--fresh']);

  const seed: Seed = {
    key: capture(output, /Publishable key:\s*(pk_\S+)/),
    closedDate: capture(output, /Closed date:\s*(\d{4}-\d{2}-\d{2})/),
    shortenedDate: capture(output, /Shortened date:\s*(\d{4}-\d{2}-\d{2})/),
  };

  writeFileSync(fileURLToPath(new URL('./seed.json', import.meta.url)), JSON.stringify(seed, null, 2));

  // The demo site reads its publishable key from this file and watches it for changes, so
  // writing it here reaches a server that is already running. Which it is: Playwright has
  // every webServer answering before this runs.
  writeFileSync(
    `${root}src/PlugPlay.DemoSite/appsettings.Local.json`,
    JSON.stringify({ PlugPlay: { PublishableKey: seed.key } }, null, 2),
  );

  await waitForDemoSiteKey(seed.key);

  console.log(
    `Seeded: key ${seed.key}, closed ${seed.closedDate}, afternoon off ${seed.shortenedDate}.`,
  );
}

/**
 * Blocks until the demo site is serving the key that was just seeded.
 *
 * The file above reaches a process that is already running, through a configuration
 * watcher, and a watcher is not instant. Without this the first test can load the salon
 * page while it still carries the previous run's key, and the widget on it answers 403:
 * a failure that looks like the widget and is really a race.
 */
async function waitForDemoSiteKey(key: string): Promise<void> {
  const deadline = Date.now() + 30_000;

  while (Date.now() < deadline) {
    try {
      const html = await (await fetch('http://localhost:5090/')).text();
      if (html.includes(key)) {
        return;
      }
    } catch {
      /* Still starting. */
    }

    await new Promise((resume) => setTimeout(resume, 250));
  }

  throw new Error('The demo site never picked up the seeded key from appsettings.Local.json.');
}

function run(command: string, args: string[]): string {
  // shell: true because docker, dotnet and npm are .cmd shims on Windows, which execFile
  // cannot start on its own.
  return execFileSync(command, args, {
    cwd: root,
    encoding: 'utf8',
    shell: true,
    stdio: ['ignore', 'pipe', 'inherit'],
  });
}

function capture(output: string, pattern: RegExp): string {
  const match = pattern.exec(output);

  if (!match?.[1]) {
    throw new Error(
      `The seeder printed nothing matching ${pattern}. Its output was:\n${output}`,
    );
  }

  return match[1];
}

export default globalSetup;
