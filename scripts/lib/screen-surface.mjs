import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

const PAGE_DIRECTIVE_RE = /^\s*@page\s+"([^"]+)"/gm;

function walk(dir, rootDir, predicate, out) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walk(full, rootDir, predicate, out);
    } else if (entry.isFile() && predicate(entry.name)) {
      out.push(path.relative(rootDir, full).replaceAll(path.sep, '/'));
    }
  }
}

export function extractPageRoutes(source) {
  const withoutBom = source.replace(/^\uFEFF/, '');
  const routes = [];
  for (const match of withoutBom.matchAll(PAGE_DIRECTIVE_RE)) {
    routes.push(match[1]);
  }
  return routes;
}

export function discoverPageRoutes(rootDir) {
  const srcDir = path.join(rootDir, 'src');
  const razorFiles = [];
  walk(srcDir, rootDir, name => name.endsWith('.razor'), razorFiles);
  razorFiles.sort();

  const discovered = [];
  for (const file of razorFiles) {
    const routes = extractPageRoutes(readFileSync(path.join(rootDir, file), 'utf8'));
    if (routes.length > 0) {
      discovered.push({ file, routes });
    }
  }
  return discovered;
}

export function collectExistingTestFiles(rootDir) {
  const files = [];
  for (const base of ['tests', 'e2e/playwright']) {
    walk(path.join(rootDir, base), rootDir, () => true, files);
  }
  return new Set(files);
}

export function verifyScreenSurface({ manifest, discovered, existingFiles }) {
  const errors = [];
  if (!manifest || typeof manifest !== 'object' || manifest.schema !== 'honua.screen_surface.v1') {
    return ['manifest schema must be "honua.screen_surface.v1"'];
  }
  if (!Array.isArray(manifest.screens)) {
    return ['manifest.screens must be an array'];
  }
  if (discovered.length === 0) {
    errors.push('discovered_surface_count must be > 0');
  }

  const byFile = new Map();
  for (const entry of manifest.screens) {
    if (!entry || typeof entry.file !== 'string' || !Array.isArray(entry.routes)) {
      errors.push(`invalid screen entry: ${JSON.stringify(entry)}`);
      continue;
    }
    if (byFile.has(entry.file)) {
      errors.push(`duplicate manifest entry for ${entry.file}`);
      continue;
    }
    byFile.set(entry.file, entry);
  }

  const discoveredMap = new Map(discovered.map(item => [item.file, item.routes]));
  for (const [file, routes] of discoveredMap) {
    const entry = byFile.get(file);
    if (!entry) {
      errors.push(`missing manifest entry for @page file ${file}`);
      continue;
    }
    for (const route of routes) {
      if (!entry.routes.includes(route)) {
        errors.push(`missing @page route "${route}" in manifest entry for ${file}`);
      }
    }
  }

  for (const [file, entry] of byFile) {
    const actualRoutes = discoveredMap.get(file);
    if (!actualRoutes) {
      errors.push(`stale manifest entry for missing @page file ${file}`);
      continue;
    }
    for (const route of entry.routes) {
      if (!actualRoutes.includes(route)) {
        errors.push(`stale @page route "${route}" in manifest entry for ${file}`);
      }
    }
    const tests = Array.isArray(entry.tests) ? entry.tests : [];
    if (entry.status !== 'ratcheted' && tests.length === 0) {
      errors.push(`covered screen ${file} must list at least one test file`);
    }
    for (const testFile of tests) {
      if (!existingFiles.has(testFile)) {
        errors.push(`stale test reference "${testFile}" in manifest entry for ${file}`);
      }
    }
  }

  return errors;
}
