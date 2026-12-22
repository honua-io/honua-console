import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  collectExistingTestFiles,
  discoverPageRoutes,
  extractPageRoutes,
  verifyScreenSurface,
} from '../lib/screen-surface.mjs';

const REPO_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const DISCOVERED = [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'] }];
const EXISTING = new Set(['tests/HomeTests.cs']);
const VALID = {
  schema: 'honua.screen_surface.v1',
  screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: ['tests/HomeTests.cs'] }],
};

function verifyErrors(manifest, discovered = DISCOVERED) {
  return verifyScreenSurface({ manifest, discovered, existingFiles: EXISTING }).join('\n');
}

test('contracts/screen-surface.json covers every @page .razor file and route directive with zero stale entries', () => {
  const manifest = JSON.parse(readFileSync(path.join(REPO_ROOT, 'contracts/screen-surface.json'), 'utf8'));
  const discovered = discoverPageRoutes(REPO_ROOT);
  const existingFiles = collectExistingTestFiles(REPO_ROOT);

  assert.ok(discovered.length > 0, 'discovered_surface_count must be > 0');
  assert.ok(discovered.reduce((sum, item) => sum + item.routes.length, 0) >= discovered.length);
  assert.deepEqual(verifyScreenSurface({ manifest, discovered, existingFiles }), []);
});

test('extractPageRoutes strips UTF-8 BOM before matching @page directives', () => {
  assert.deepEqual(extractPageRoutes('\uFEFF@page "/operate/temporal"\n@page "/operate/temporal/{Id}"\n'), [
    '/operate/temporal',
    '/operate/temporal/{Id}',
  ]);
});

test('verifyScreenSurface fails closed on empty discovery and missing files or routes', () => {
  assert.equal(verifyErrors(VALID), '');
  assert.match(verifyErrors(VALID, []), /discovered_surface_count must be > 0/);
  assert.match(verifyErrors({ schema: 'honua.screen_surface.v1', screens: [] }), /missing manifest entry/);
  const missingRoute = {
    schema: 'honua.screen_surface.v1',
    screens: [{ file: 'src/Pages/Home.razor', routes: ['/home'], status: 'covered', tests: ['tests/HomeTests.cs'] }],
  };
  assert.match(verifyErrors(missingRoute), /missing @page route "\/"/);
});

test('verifyScreenSurface fails closed on stale entries, duplicates, and missing tests', () => {
  const stale = {
    schema: 'honua.screen_surface.v1',
    screens: [...VALID.screens, { file: 'src/Pages/Gone.razor', routes: ['/gone'], status: 'covered', tests: ['tests/HomeTests.cs'] }],
  };
  assert.match(verifyErrors(stale), /stale manifest entry/);

  assert.match(verifyErrors({ schema: 'honua.screen_surface.v1', screens: [...VALID.screens, VALID.screens[0]] }), /duplicate manifest entry/);

  const staleTest = {
    schema: 'honua.screen_surface.v1',
    screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: ['tests/Missing.cs'] }],
  };
  assert.match(verifyErrors(staleTest), /stale test reference/);

  const emptyTests = {
    schema: 'honua.screen_surface.v1',
    screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: [] }],
  };
  assert.match(verifyErrors(emptyTests), /must list at least one test file/);
});
