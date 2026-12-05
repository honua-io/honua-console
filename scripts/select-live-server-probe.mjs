import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { appendFileSync, mkdtempSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const HISTORICAL_SERVER_IMAGE = /^ghcr\.io\/honua-io\/honua-server(?::[A-Za-z0-9_.-]+)?@sha256:f3010ae672447e74061b66c2a6bbec9478d22e57507f50790657056f62e087f2$/;

export const NATIVE_PROBE_OVERLAY = 'e2e/docker-compose.native-probe.yml';

// The chiseled serving image has no shell and declares `/app/honua-healthcheck` as its
// HEALTHCHECK; older published images declare a Bash probe. Follow what the image itself declares,
// so the live journey can start both without a per-run flag.
export function liveServerProbeOverlay(healthcheck) {
  const command = Array.isArray(healthcheck?.Test) ? healthcheck.Test : [];
  return command.some(part => typeof part === 'string' && part.includes('/app/honua-healthcheck'))
    ? NATIVE_PROBE_OVERLAY
    : '';
}

// The released nightly used by the browser diagnostics requires the old development key.
// Store a per-job substitute only in a private runner file, outside artifacts and job variables.
export function createHistoricalKeyOverlay(image, runnerTemp) {
  if (!HISTORICAL_SERVER_IMAGE.test(image)) return '';

  const directory = mkdtempSync(join(runnerTemp, 'honua-console-historical-'));
  const overlay = join(directory, 'compose.json');
  const environment = { Security__ConnectionEncryption__MasterKey: randomBytes(32).toString('hex') };
  writeFileSync(overlay, JSON.stringify({ services: { 'honua-server': { environment } } }), { mode: 0o600 });
  return overlay;
}

function main() {
  const image = process.env.HONUA_CONSOLE_E2E_SERVER_IMAGE;
  if (!image) throw new Error('Set HONUA_CONSOLE_E2E_SERVER_IMAGE before selecting its readiness probe');
  execFileSync('docker', ['pull', '--quiet', image], { stdio: ['ignore', 'ignore', 'inherit'] });
  const declared = execFileSync('docker', ['image', 'inspect', '--format', '{{json .Config.Healthcheck}}', image],
    { encoding: 'utf8' });
  const overlay = liveServerProbeOverlay(JSON.parse(declared));
  const historical = createHistoricalKeyOverlay(image, process.env.RUNNER_TEMP);
  appendFileSync(process.env.GITHUB_ENV, `HONUA_CONSOLE_E2E_PROBE_OVERLAY=${overlay}\n`
    + `HONUA_CONSOLE_E2E_HISTORICAL_OVERLAY=${historical}\n`);
  console.log(overlay
    ? `Server image declares the native readiness probe; applying ${overlay}`
    : 'Server image declares a shell readiness probe; keeping the default Bash probe');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main();
}
