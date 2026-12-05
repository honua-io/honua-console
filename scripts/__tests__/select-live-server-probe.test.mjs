import assert from 'node:assert/strict';
import { mkdtempSync, readdirSync, readFileSync, rmSync, statSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname } from 'node:path';
import { test } from 'node:test';
import { NATIVE_PROBE_OVERLAY, createHistoricalKeyOverlay, liveServerProbeOverlay } from '../select-live-server-probe.mjs';

const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

test('the chiseled rc.2 image gets the native readiness probe overlay', () => {
  const chiseled = { Test: ['CMD', '/app/honua-healthcheck', '--ready'], Interval: 30000000000 };
  assert.equal(liveServerProbeOverlay(chiseled), NATIVE_PROBE_OVERLAY);
});

test('an image with a Bash probe, or no declared probe, keeps the default compose probe', () => {
  const bash = { Test: ['CMD', 'bash', '-c', 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf ...'] };
  assert.equal(liveServerProbeOverlay(bash), '');
  assert.equal(liveServerProbeOverlay(null), '');
  assert.equal(liveServerProbeOverlay({}), '');
});

test('the overlay replaces only the server readiness command with the native probe', () => {
  const overlay = read(NATIVE_PROBE_OVERLAY);
  assert.match(overlay, /honua-server:\n\s+healthcheck:\n\s+test: \["CMD", "\/app\/honua-healthcheck", "--ready"\]/);
});

test('only the published legacy digest receives a runner-private test key', t => {
  const scratch = mkdtempSync(`${tmpdir()}/honua-console-overlay-test-`);
  t.after(() => rmSync(scratch, { recursive: true }));
  const registry = 'ghcr.io/honua-io/honua-server';
  const digest = 'sha256:f3010ae672447e74061b66c2a6bbec9478d22e57507f50790657056f62e087f2';
  const candidates = [
    `${registry}:nightly-aot-786dc6e@sha256:${'0'.repeat(64)}`,
    `${registry}:nightly-aot-786dc6e`,
    `ghcr.io/other/honua-server@${digest}`,
    'honua-server:candidate',
  ];
  for (const candidate of candidates) {
    assert.equal(createHistoricalKeyOverlay(candidate, scratch), '');
  }
  assert.deepEqual(readdirSync(scratch), []);

  const first = createHistoricalKeyOverlay(`${registry}@${digest}`, scratch);
  const second = createHistoricalKeyOverlay(`${registry}:nightly-aot-786dc6e@${digest}`, scratch);
  const secret = JSON.parse(readFileSync(first, 'utf8')).services['honua-server'].environment;
  const key = secret.Security__ConnectionEncryption__MasterKey;
  assert.equal(dirname(dirname(first)), scratch);
  assert.equal(statSync(first).mode & 0o777, 0o600);
  assert.deepEqual(Object.keys(secret), ['Security__ConnectionEncryption__MasterKey']);
  assert.match(key, /^[a-f0-9]{64}$/);
  assert.equal(readFileSync(second, 'utf8').includes(key), false);
});

test('every live-journey compose command applies the selected fixture overlays', () => {
  const workflow = read('.github/workflows/console-live-journey.yml');
  const commands = workflow.split('\n').filter(line => line.includes('docker compose -f e2e/docker-compose.yml'));
  assert.ok(commands.length >= 7);
  for (const command of commands) {
    assert.match(command, /docker-compose\.(auth|studio-customer|server-tls)\.yml \$\{HONUA_CONSOLE_E2E_PROBE_OVERLAY:\+-f "\$HONUA_CONSOLE_E2E_PROBE_OVERLAY"\} \$\{HONUA_CONSOLE_E2E_HISTORICAL_OVERLAY:\+-f "\$HONUA_CONSOLE_E2E_HISTORICAL_OVERLAY"\} /,
      command.trim());
  }
  assert.equal(workflow.match(/node scripts\/select-live-server-probe\.mjs/g)?.length, 2);
});

test('each live-journey job selects the probe before it first starts compose', () => {
  const workflow = read('.github/workflows/console-live-journey.yml');
  const jobs = workflow.split('\njobs:\n')[1].split(/\n  [\w-]+:\n/)
    .filter(job => job.includes('docker compose -f e2e/docker-compose.yml'));
  assert.equal(jobs.length, 2);
  for (const job of jobs) {
    const select = job.indexOf('node scripts/select-live-server-probe.mjs');
    assert.ok(select >= 0 && select < job.indexOf('docker compose -f e2e/docker-compose.yml'));
  }
});
