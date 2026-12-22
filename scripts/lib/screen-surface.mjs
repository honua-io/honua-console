import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

const PAGE_DIRECTIVE_RE = /^\s*@page\s+"([^"]+)"/gm;

function walk(dir, rootDir, predicate) {
  const results = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory() && entry.name === 'node_modules') {
      continue;
    }
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walk(full, rootDir, predicate));
    } else if (entry.isFile() && predicate(entry.name)) {
      results.push(path.relative(rootDir, full).replaceAll(path.sep, '/'));
    }
  }
  return results;
}

export function extractPageRoutes(source) {
  const withoutBom = source.replace(/^\uFEFF/, '');
  return [...withoutBom.matchAll(PAGE_DIRECTIVE_RE)].map(match => match[1]);
}

export function discoverPageRoutes(rootDir) {
  const razorFiles = walk(path.join(rootDir, 'src'), rootDir, name => name.endsWith('.razor')).sort();
  return razorFiles
    .map(file => ({ file, routes: extractPageRoutes(readFileSync(path.join(rootDir, file), 'utf8')) }))
    .filter(item => item.routes.length > 0);
}

export function collectExistingTestFiles(rootDir) {
  const files = ['tests', 'e2e/playwright'].flatMap(base => walk(path.join(rootDir, base), rootDir, () => true));
  return new Set(files);
}

function indexManifestScreens(screens) {
  const byFile = new Map();
  const errors = [];
  for (const entry of screens) {
    if (!entry || typeof entry.file !== 'string' || !Array.isArray(entry.routes)) {
      errors.push(`invalid screen entry: ${JSON.stringify(entry)}`);
    } else if (byFile.has(entry.file)) {
      errors.push(`duplicate manifest entry for ${entry.file}`);
    } else {
      byFile.set(entry.file, entry);
    }
  }
  return { byFile, errors };
}

function findMissingFromManifest(discoveredMap, byFile) {
  const errors = [];
  for (const [file, routes] of discoveredMap) {
    const entry = byFile.get(file);
    if (!entry) {
      errors.push(`missing manifest entry for @page file ${file}`);
      continue;
    }
    const missing = routes.filter(route => !entry.routes.includes(route));
    errors.push(...missing.map(route => `missing @page route "${route}" in manifest entry for ${file}`));
  }
  return errors;
}

function findEntryErrors(entry, actualRoutes, existingFiles) {
  const { file } = entry;
  if (!actualRoutes) {
    return [`stale manifest entry for missing @page file ${file}`];
  }
  const staleRoutes = entry.routes
    .filter(route => !actualRoutes.includes(route))
    .map(route => `stale @page route "${route}" in manifest entry for ${file}`);
  const tests = Array.isArray(entry.tests) ? entry.tests : [];
  const missingTests = entry.status !== 'ratcheted' && tests.length === 0
    ? [`covered screen ${file} must list at least one test file`]
    : [];
  const staleTests = tests
    .filter(testFile => !existingFiles.has(testFile))
    .map(testFile => `stale test reference "${testFile}" in manifest entry for ${file}`);
  return [...staleRoutes, ...missingTests, ...staleTests];
}

export function verifyScreenSurface({ manifest, discovered, existingFiles }) {
  if (!manifest || typeof manifest !== 'object' || manifest.schema !== 'honua.screen_surface.v1') {
    return ['manifest schema must be "honua.screen_surface.v1"'];
  }
  if (!Array.isArray(manifest.screens)) {
    return ['manifest.screens must be an array'];
  }
  const errors = discovered.length === 0 ? ['discovered_surface_count must be > 0'] : [];
  const { byFile, errors: indexErrors } = indexManifestScreens(manifest.screens);
  const discoveredMap = new Map(discovered.map(item => [item.file, item.routes]));
  errors.push(...indexErrors, ...findMissingFromManifest(discoveredMap, byFile));
  for (const entry of byFile.values()) {
    errors.push(...findEntryErrors(entry, discoveredMap.get(entry.file), existingFiles));
  }
  return errors;
}
