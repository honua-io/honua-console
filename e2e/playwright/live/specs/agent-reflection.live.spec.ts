import { test, expect, type Locator, type Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { randomBytes } from 'node:crypto';
import { execFileSync } from 'node:child_process';
// @ts-expect-error This shared driver is an ESM JavaScript module used by CI and Playwright.
import { exerciseAgentPublication, exerciseAgentRecovery } from '../../../../scripts/agent-customer-journey.mjs';

// @ts-expect-error Shared ESM evidence helper used by Playwright and CI.
import { captureMilestone } from '../../../../scripts/journey-gallery.mjs';

async function scrollForMilestone(subject: Locator) {
  await expect(() => subject.scrollIntoViewIfNeeded()).toPass({ timeout: 15_000 });
}

async function approveReflectionProposal(page: Page, go: (path: string) => Promise<void>, proposal: { consoleProposalId: string }) {
  await go(`/inbox?proposalId=${encodeURIComponent(proposal.consoleProposalId)}`);
  const id = proposal.consoleProposalId.replaceAll('\\', '\\\\').replaceAll('"', '\\"');
  const panel = page.locator(`[data-proposal-id="${id}"]:has([data-proposal-status])`).last();
  await expect(panel).toBeVisible({ timeout: 45_000 });
  await expect(panel.locator('[data-proposal-approve]')).toBeEnabled();
  await panel.locator('[data-proposal-approve]').click();
  // Submitted says "Approved — …". Every later status says "Approval recorded — …".
  // "Decision returned — proposal is still awaiting approval." matches neither.
  await expect(panel.locator('[data-proposal-action-message]')).toContainText(/Approved —|Approval recorded —/, { timeout: 30_000 });
}

function required(name: string): string {
  const value = process.env[name];
  if (!value) throw new Error(`${name} is required for the real quickstart journey`);
  return value;
}

// The managed services are the serving server and its database, so the recovery scenario stops the
// database on purpose. From that stop until recovery is confirmed, server errors, the browser's
// failed-load messages and network churn from the restart are the expected outage; every other failure counts.
function recordFailures(page: Page, origins: Set<string>, journal: { errors: string[]; outage: boolean }) {
  const { errors } = journal;
  page.on('pageerror', error => errors.push(`pageerror: ${error.name}`));
  page.on('console', message => {
    if (message.type() === 'error' && !journal.outage) errors.push(`console error at ${message.location().url.split('?')[0]}`);
  });
  page.on('response', response => {
    const url = new URL(response.url());
    if (origins.has(url.origin) && response.status() >= 400 && !(journal.outage && response.status() >= 500))
      errors.push(`${response.status()} ${response.request().method()} ${url.origin}${url.pathname}`);
  });
  page.on('requestfailed', request => {
    const reason = request.failure()?.errorText;
    if (reason === 'net::ERR_ABORTED' || (journal.outage && reason === 'net::ERR_NETWORK_CHANGED')) return;
    const url = new URL(request.url());
    if (origins.has(url.origin)) errors.push(`request failed ${url.origin}${url.pathname}: ${reason}`);
  });
}

test('Console reflects agent changes in the customer quickstart', async ({ page }, info) => {
  const consoleUrl = required('HONUA_REFLECTION_CONSOLE_URL');
  const managerUrl = required('HONUA_REFLECTION_MANAGER_URL');
  const serverUrl = required('HONUA_REFLECTION_SERVER_URL');
  const managerProposer = required('HONUA_REFLECTION_MANAGER_PROPOSER');
  const managerApprover = required('HONUA_REFLECTION_MANAGER_APPROVER');
  const serverProposer = required('HONUA_REFLECTION_SERVER_PROPOSER');
  const serverApprover = required('HONUA_REFLECTION_SERVER_APPROVER');
  const managerActor = required('HONUA_REFLECTION_MANAGER_ACTOR');
  const serverActor = required('HONUA_REFLECTION_SERVER_ACTOR');
  const composeDir = required('HONUA_REFLECTION_COMPOSE_DIR');
  const connectionName = required('HONUA_REFLECTION_CONNECTION_NAME');
  const sshHost = process.env.HONUA_REFLECTION_SSH_HOST;
  if (!/^\/[A-Za-z0-9_./-]+$/.test(composeDir) || (sshHost && !/^[A-Za-z0-9_.-]+$/.test(sshHost)))
    throw new Error('The isolated Compose path or SSH host is invalid');
  const completed: string[] = [];
  const errors: string[] = [];
  const failures: string[] = [];
  const failureDetails: Array<{ stage: string; message: string }> = [];
  const origins = new Set([consoleUrl, managerUrl, serverUrl].map(value => new URL(value).origin));
  // The recovery scenario stops the serving server's database on purpose (see recordFailures).
  const recoveryService = 'postgres';
  const journal = { errors, outage: false };
  recordFailures(page, origins, journal);
  const check = async (stage: string, action: () => Promise<void>) => {
    try { await action(); completed.push(stage); }
    catch (error) {
      failures.push(stage);
      const message = (error instanceof Error ? error.message : String(error)).split('\n').slice(0, 8).join('\n');
      failureDetails.push({ stage, message: message.replace(/\?[^\s)]+/g, '?[redacted]') });
    }
  };
  const go = async (path: string) => { await page.goto(new URL(path, consoleUrl).href, { waitUntil: 'domcontentloaded' }); };
  const approve = (proposal: { consoleProposalId: string }) => approveReflectionProposal(page, go, proposal);
  try {
    await go('/auth/login?returnTo=/version.json');
    await go('/auth/server/login?profileId=local-dev&returnTo=%2Foperate%2Fdeploy');
    await page.locator('#username').fill(required('HONUA_REFLECTION_CUSTOMER_USER'));
    await page.locator('#password').fill(required('HONUA_REFLECTION_CUSTOMER_PASSWORD'));
    await page.locator('#kc-login').click();
    await page.waitForURL('**/operate/deploy');
    let proposalId = '';
    await exerciseAgentRecovery({
      managerUrl, proposerKey: managerProposer, approverKey: managerApprover, approve,
      service: recoveryService,
      stopService: async () => {
        journal.outage = true;
        const args = ['docker', 'compose', '--project-directory', composeDir, 'stop', recoveryService];
        if (sshHost) execFileSync('ssh', [sshHost, ...args], { stdio: 'ignore', timeout: 60_000 });
        else execFileSync(args[0], args.slice(1), { stdio: 'ignore', timeout: 60_000 });
      },
      observe: async (stage: string, value: any) => {
        if (stage === 'revision') await check('agent-live-revision', async () => {
          await go('/operate/deploy');
          const observed = page.locator('[data-observed-serving]');
          await expect(observed).toContainText(value.observedImageId, { timeout: 30_000 });
          await expect(observed).toContainText(value.serverVersion);
          await scrollForMilestone(observed);
          await captureMilestone(page, info, '01-live-serving-revision');
        });
        if (stage === 'finding') await check('agent-degradation-finding', async () => {
          await go('/operate/health');
          const managed = page.locator(`[data-managed-target="compose-local"] [data-managed-service="${recoveryService}"]`);
          await expect(managed).toContainText(/unhealthy/i, { timeout: 45_000 });
          await scrollForMilestone(managed);
          await captureMilestone(page, info, '02-health-degraded');
          await go('/operate/copilot');
          const finding = page.locator('[data-finding-rule="managed-compose-service-unhealthy"]').first();
          await expect(finding).toContainText(/managed compose service unhealthy/i, { timeout: 45_000 });
          await scrollForMilestone(finding);
          await captureMilestone(page, info, '03-finding-shown');
        });
        if (stage === 'pending') {
          proposalId = value.proposalId;
          await check('agent-audit-ownership', async () => {
            expect(proposalId).toBeTruthy(); expect(value.requestedBy).toBe(managerActor);
            await go('/inbox');
            const proposal = page.locator(`button[data-proposal-id="manager:${proposalId}"]`);
            const row = page.getByRole('row').filter({ has: proposal });
            await expect(row).toContainText(/awaiting approval/i, { timeout: 45_000 });
            await expect(row).toContainText(value.requestedBy);
            const panel = page.locator('section[data-proposal-id]').filter({ hasText: `manager:${proposalId}` });
            await expect(async () => {
              if (!(await panel.isVisible())) await proposal.click();
              await expect(panel).toBeVisible({ timeout: 3_000 });
            }).toPass({ timeout: 30_000 });
            await scrollForMilestone(panel.locator('[data-proposal-status]'));
            await captureMilestone(page, info, '04-restart-awaiting-approval');
          });
        }
        if (stage === 'recovered') await check('agent-approval-recovery', async () => {
          const panel = page.locator('section[data-proposal-id]').filter({ hasText: `manager:${proposalId}` });
          const serverOutcome = String(value.proposal.status);
          expect(['Completed', 'Succeeded']).toContain(serverOutcome);
          await expect(panel.locator('[data-proposal-status]')).toHaveAttribute('data-proposal-status', serverOutcome, { timeout: 45_000 });
          await scrollForMilestone(panel.locator('[data-proposal-status]'));
          await captureMilestone(page, info, '05-restart-completed');
          await go('/operate/health');
          const managed = page.locator(`[data-managed-target="compose-local"] [data-managed-service="${recoveryService}"]`);
          await expect(managed).toContainText(/\bhealthy\b/i, { timeout: 45_000 });
          await expect(managed).not.toContainText(/unhealthy/i);
          journal.outage = false;
          await scrollForMilestone(managed);
          await captureMilestone(page, info, '06-health-recovered');
        });
      },
    });
    journal.outage = false;
    // Wait for the serving server's readiness probe to clear any transient DB circuit-breaker
    // state after the managed postgres recovery restart before starting agent publication.
    await expect.poll(async () => {
      try {
        const probe = await fetch(new URL('/healthz/ready', serverUrl), { signal: AbortSignal.timeout(5_000) });
        return probe.status;
      } catch { return 0; }
    }, { timeout: 60_000, intervals: [1_000, 2_000] }).toBe(200);
    const suffix = randomBytes(5).toString('hex');
    const fixture = new URL('../fixtures/', import.meta.url);
    const fields = { name: 'esriFieldTypeString', population: 'esriFieldTypeBigInteger', rating: 'esriFieldTypeDouble' };
    const seen: Array<{ dataset: string; connectionId: string; storageLayerId: number; geometryType: string }> = [];
    await exerciseAgentPublication({
      serverUrl, proposerKey: serverProposer, verifierKey: serverApprover, expectedActor: serverActor, approve,
      catalogConnectionName: connectionName,
      datasets: [
        { format: 'geojson', name: `agent_regions_${suffix}`, data: readFileSync(new URL('customer-regions.geojson', fixture), 'utf8'), geometryType: 'Polygon', fields },
        { format: 'geojson', name: `agent_sites_${suffix}`, data: readFileSync(new URL('customer-sites.geojson', fixture), 'utf8'), geometryType: 'Point', fields },
      ],
      observe: async (_stage: string, record: any) => { seen.push(record); },
    });
    expect(seen, 'both actual agent publications must be observed').toHaveLength(2);
    expect(seen.map(({ dataset, geometryType }) => ({ dataset, geometryType }))).toEqual([
      { dataset: `agent_regions_${suffix}`, geometryType: 'esriGeometryPolygon' },
      { dataset: `agent_sites_${suffix}`, geometryType: 'esriGeometryPoint' },
    ]);
    await check('agent-published-services', async () => {
      for (const record of seen) {
        await go('/operate/services');
        await expect(page.locator('body')).toContainText(record.dataset, { timeout: 30_000 });
        await go('/operate/layers');
        // The Layers page uses a connection-scoped canonical resource ID in the detail URL.
        const resourceId = `${record.connectionId.toLowerCase()}-layer-${record.storageLayerId}`;
        const detailLink = page.locator(`a[href$="/operate/layers/${resourceId}"]:not([aria-label])`);
        const row = page.getByRole('region', { name: 'Published service layers', exact: true })
          .locator(`tr[data-service-id="${record.dataset}"][data-layer-id="${record.storageLayerId}"]`)
          .filter({ has: detailLink, visible: true });
        const link = row.locator(detailLink);
        await expect(link).toBeVisible({ timeout: 30_000 });
        await expect(row).toContainText(record.dataset);
        const isPoint = record.geometryType === 'esriGeometryPoint';
        const geometry = isPoint ? 'point' : 'polygon';
        await expect(row).toContainText(isPoint ? /\bPoint\b/i : /\b(?:Multi)?Polygon\b/i);
        if (isPoint) await expect(row).not.toContainText(/multipoint/i);
        await scrollForMilestone(row);
        await captureMilestone(page, info, `07-published-${geometry}-layers-geometry`);
        const detailPath = await link.getAttribute('href');
        expect(detailPath, 'the published layer must link to its detail').toBeTruthy();
        await go(detailPath!);
        await page.getByRole('tab', { name: /^Fields & Filter/ }).click();
        for (const [name, type] of Object.entries({ name: 'String', population: 'BigInteger', rating: 'Double' }))
          await expect(page.locator(`[data-field-row][data-field-name="${name}"]`).getByRole('cell', { name: type, exact: true })).toBeVisible({ timeout: 30_000 });
        await scrollForMilestone(page.locator('[data-field-row][data-field-name="rating"]'));
        await captureMilestone(page, info, `08-published-${geometry}-field-types`);
      }
      await go('/operate/connections');
      await expect(page.locator('body')).toContainText(connectionName, { timeout: 30_000 });
    });
  } finally {
    const stages = ['agent-live-revision', 'agent-degradation-finding', 'agent-approval-recovery', 'agent-published-services', 'agent-audit-ownership'];
    const qualificationComplete = stages.every(stage => completed.includes(stage)) && failures.length === 0 && errors.length === 0;
    await info.attach('agent-reflection-progress.json', { contentType: 'application/json',
      body: Buffer.from(JSON.stringify({ completed, failureDetails, qualificationComplete })) });
    expect.soft(qualificationComplete, 'every required agent journey stage must qualify').toBe(true);
    expect.soft(errors, 'no failed Console or server requests or browser errors').toEqual([]);
    expect.soft(failures, 'all agent changes must be visible in Console').toEqual([]);
  }
});
