import { expect, test } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { sweepLeftovers } from './cleanup';
import { installedOperator, signIn, signOut } from './operator';
import { consoleUrl } from './run';
import { watchStackHealth } from './stack-checks';
import {
  approveProposal, buildStudioMap, deleteEverything, fetchTiles, importFixtures, mintAgentKey, publishSites,
  queryOgcFeatures, readConsoleVersion, readImportReports, readWfs, readWms, useMcp, type Journey,
} from './steps';

// journey-installed: one operator's first day on a real installed stack, recorded in journey-installed.json.
const receiptPath = path.resolve(process.env.HONUA_GATE_RECEIPT_PATH ?? 'journey-installed.json');
const signInStep = 'sign in with an authenticator code';
const cleanUpStep = 'delete everything the journey made';
const healthStep = 'zero console errors and failed network calls';

const steps: Array<[string, (journey: Journey) => Promise<void>]> = [
  [signInStep, async journey => {
    await signIn(journey.page, consoleUrl, installedOperator());
    journey.consoleVersion = await readConsoleVersion(journey);
  }],
  ['add GeoJSON, shapefile and GeoPackage data', importFixtures],
  ['read each import report', readImportReports],
  ['publish the GeoJSON table as a layer', publishSites],
  ['build, style in Maputnik, save and reopen a Studio map', buildStudioMap],
  ['mint an agent API key', mintAgentKey],
  ['fetch a vector tile and a raster tile', fetchTiles],
  ['query the layer through OGC API Features', queryOgcFeatures],
  ['read WFS capabilities and GetFeature', readWfs],
  ['read WMS capabilities and GetMap', readWms],
  ['list MCP tools and call a read tool with the API key', useMcp],
  ['approve the agent proposal in the Console', approveProposal],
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
  const journey: Journey = { page, api, reportLinks: new Map(), apiKey: '', proposalId: '', consoleVersion: null };
  try {
    for (const [name, step] of steps) {
      await test.step(name, () => step(journey));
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
