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

test('contracts/screen-surface.json covers every @page .razor file and route directive with zero stale entries', () => {
  const manifest = JSON.parse(readFileSync(path.join(REPO_ROOT, 'contracts/screen-surface.json'), 'utf8'));
  const discovered = discoverPageRoutes(REPO_ROOT);
  const existingFiles = collectExistingTestFiles(REPO_ROOT);

  assert.ok(discovered.length > 0, 'discovered_surface_count must be > 0');
  const routeCount = discovered.reduce((sum, item) => sum + item.routes.length, 0);
  assert.ok(routeCount >= discovered.length);
  const errors = verifyScreenSurface({ manifest, discovered, existingFiles });
  assert.deepEqual(errors, []);
});

test('extractPageRoutes strips UTF-8 BOM before matching @page directives', () => {
  assert.deepEqual(extractPageRoutes('\uFEFF@page "/operate/temporal"\n@page "/operate/temporal/{Id}"\n'), [
    '/operate/temporal',
    '/operate/temporal/{Id}',
  ]);
});

test('verifyScreenSurface fails closed on empty discovery, missing routes, stale entries, duplicates, and missing tests', () => {
  const discovered = [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'] }];
  const existingFiles = new Set(['tests/HomeTests.cs']);
  const valid = {
    schema: 'honua.screen_surface.v1',
    screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: ['tests/HomeTests.cs'] }],
  };

  assert.deepEqual(verifyScreenSurface({ manifest: valid, discovered, existingFiles }), []);

  assert.match(
    verifyScreenSurface({ manifest: valid, discovered: [], existingFiles }).join('\n'),
    /discovered_surface_count must be > 0/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: { schema: 'honua.screen_surface.v1', screens: [] },
      discovered,
      existingFiles,
    }).join('\n'),
    /missing manifest entry/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: {
        schema: 'honua.screen_surface.v1',
        screens: [{ file: 'src/Pages/Home.razor', routes: ['/home'], status: 'covered', tests: ['tests/HomeTests.cs'] }],
      },
      discovered,
      existingFiles,
    }).join('\n'),
    /missing @page route "\/"/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: {
        schema: 'honua.screen_surface.v1',
        screens: [
          ...valid.screens,
          { file: 'src/Pages/Gone.razor', routes: ['/gone'], status: 'covered', tests: ['tests/HomeTests.cs'] },
        ],
      },
      discovered,
      existingFiles,
    }).join('\n'),
    /stale manifest entry/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: {
        schema: 'honua.screen_surface.v1',
        screens: [...valid.screens, valid.screens[0]],
      },
      discovered,
      existingFiles,
    }).join('\n'),
    /duplicate manifest entry/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: {
        schema: 'honua.screen_surface.v1',
        screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: ['tests/Missing.cs'] }],
      },
      discovered,
      existingFiles,
    }).join('\n'),
    /stale test reference/,
  );

  assert.match(
    verifyScreenSurface({
      manifest: {
        schema: 'honua.screen_surface.v1',
        screens: [{ file: 'src/Pages/Home.razor', routes: ['/home', '/'], status: 'covered', tests: [] }],
      },
      discovered,
      existingFiles,
    }).join('\n'),
    /must list at least one test file/,
  );
});
