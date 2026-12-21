import { expect, test } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { sweepLeftovers } from './cleanup';
import { authenticatorSecret, signOut } from './operator';
import { watchStackHealth } from './stack-checks';
import {
  approveProposal, deleteEverything, fetchTiles, importFixtures, mintAgentKey, publishMapRoute, publishSites,
  queryOgcFeatures, readImportReports, readWfs, readWms, signInAndReadVersion, styleSites, useMcp, type Journey, type JourneyStep,
} from './steps';

// journey-installed: one operator's first day on a real installed stack, recorded in journey-installed.json.
const receiptPath = path.resolve(process.env.HONUA_GATE_RECEIPT_PATH ?? 'journey-installed.json');
const signInStep = authenticatorSecret()
  ? 'sign in with an authenticator code'
  : 'sign in through the identity provider';
const cleanUpStep = 'delete the service, tables and API key the journey made';
const healthStep = 'zero console errors and failed network calls';

const steps: Array<[string, JourneyStep]> = [
  [signInStep, signInAndReadVersion],
  ['add GeoJSON, shapefile and GeoPackage data', importFixtures],
  ['read each import report', readImportReports],
  ['publish the GeoJSON table as a layer', publishSites],
  ['colour the layer by category and reopen the saved style', styleSites],
  ['mint an agent API key', mintAgentKey],
  ['fetch a vector tile and a raster tile', fetchTiles],
  ['query the layer through OGC API Features', queryOgcFeatures],
  ['read WFS capabilities and GetFeature', readWfs],
  ['read WMS capabilities and GetMap', readWms],
  ['list MCP tools and call a read tool with the API key', useMcp],
  ['approve the agent proposal in the Console', approveProposal],
  ['publish a hosted map route through an approved agent proposal and reopen it', publishMapRoute],
  [cleanUpStep, deleteEverything],
  ['sign out', journey => signOut(journey.page)],
];
const passedChecks: string[] = [];
let consoleVersion: string | null = null;

test.afterAll(() => {
  const expectedChecks = [...steps.map(([name]) => name), healthStep];
  mkdirSync(path.dirname(receiptPath), { recursive: true });
  writeFileSync(receiptPath, JSON.stringify({
    row: 'journey-installed',
    executed: passedChecks.includes(signInStep),
    passed: expectedChecks.every(name => passedChecks.includes(name)),
    checkCount: passedChecks.length,
    expectedCheckCount: expectedChecks.length,
    checks: passedChecks,
    consoleVersion,
    finishedAt: new Date().toISOString(),
  }, null, 2) + '\n');
});

test('an operator runs a first day on the installed stack', async ({ page, playwright }) => {
  const failures = watchStackHealth(page);
  const api = await playwright.request.newContext({ userAgent: await page.evaluate(() => navigator.userAgent) });
  let journey: Journey = { page, api, reportLinks: new Map(), layerId: '', apiKey: '', proposalId: '', consoleVersion: null };
  try {
    for (const [name, step] of steps) {
      const findings = await test.step(name, () => step(journey));
      journey = { ...journey, ...findings };
      passedChecks.push(name);
      consoleVersion = journey.consoleVersion;
    }
    expect(failures, 'no browser errors and no failed calls to the stack').toEqual([]);
    passedChecks.push(healthStep);
  } finally {
    // A failed run must not leave a live key or data behind.
    if (passedChecks.includes(signInStep) && !passedChecks.includes(cleanUpStep)) await sweepLeftovers(page);
    await api.dispose();
  }
});
