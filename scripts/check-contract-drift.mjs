#!/usr/bin/env node
import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { resolveWithinRoot } from "./lib/path-guard.mjs";

const SHA256_RE = /^[0-9a-f]{64}$/;
const SHA1_RE = /^[0-9a-f]{40}$/;
const DATE_RE = /^\d{4}-\d{2}-\d{2}$/;
const REPO_RE = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/;
const MS_PER_DAY = 86_400_000;

function readJson(filePath, label) {
  if (!existsSync(filePath)) {
    throw new Error(`Missing ${label}: ${filePath}`);
  }
  return JSON.parse(readFileSync(filePath, "utf8"));
}

function parseUtcDate(value, label) {
  if (typeof value !== "string" || !DATE_RE.test(value)) {
    throw new Error(`Invalid ${label} date (expected YYYY-MM-DD): ${String(value)}`);
  }
  const timestamp = Date.parse(`${value}T00:00:00Z`);
  if (Number.isNaN(timestamp)) {
    throw new Error(`Unparseable ${label} date: ${value}`);
  }
  return timestamp;
}

function validateEntryFields(entry, label) {
  const errors = [];
  const hasSourceRepo = typeof entry.sourceRepository === "string" && entry.sourceRepository.length > 0;
  const hasCanonicalUrl = typeof entry.canonicalUrl === "string" && entry.canonicalUrl.length > 0;
  if (!hasSourceRepo && !hasCanonicalUrl) {
    errors.push(`${label}: missing sourceRepository or canonicalUrl.`);
  }
  if (typeof entry.sourcePath !== "string" || entry.sourcePath.length === 0) {
    errors.push(`${label}: missing sourcePath.`);
  }
  if (typeof entry.sourceCommit !== "string" || !SHA1_RE.test(entry.sourceCommit)) {
    errors.push(`${label}: sourceCommit must be a 40-character lowercase SHA.`);
  }
  if (typeof entry.sha256 !== "string" || !SHA256_RE.test(entry.sha256)) {
    errors.push(`${label}: sha256 must be a 64-character lowercase hex digest.`);
  }
  if (!Number.isInteger(entry.bytes) || entry.bytes < 0) {
    errors.push(`${label}: bytes must be a non-negative integer.`);
  }
  return errors;
}

function verifyCompanionProvenance(root, entry, label) {
  if (!entry.provenanceFile) return [];
  const companionPath = resolveWithinRoot(root, entry.provenanceFile);
  if (!companionPath) {
    return [`${label}: unsafe or invalid provenanceFile '${String(entry.provenanceFile)}'.`];
  }
  let companion;
  try {
    companion = readJson(companionPath, `${label} provenance file`);
  } catch (error) {
    return [`${label}: ${error.message}`];
  }
  const checks = [
    ["sha256", companion.sha256 !== entry.sha256],
    ["sourceCommit", companion.sourceCommit !== entry.sourceCommit],
    ["sourcePath", companion.sourcePath !== entry.sourcePath],
    ["sourceRepository", Boolean(entry.sourceRepository) && companion.sourceRepository !== entry.sourceRepository],
    ["canonicalUrl", Boolean(entry.canonicalUrl) && companion.canonicalUrl !== entry.canonicalUrl],
  ];
  return checks
    .filter(([, mismatch]) => mismatch)
    .map(([field]) => `${label}: companion ${entry.provenanceFile} ${field} does not match manifest.`);
}

function checkEntryStaleness(entry, label, context) {
  if (!context.checkStaleness) return { staleItem: null, errors: [] };
  let syncedMs;
  try {
    syncedMs = parseUtcDate(entry.syncedAt, `${label} syncedAt`);
  } catch (error) {
    return { staleItem: null, errors: [error.message] };
  }
  const maxAgeDays = context.maxAgeDaysOverride ?? entry.maxAgeDays;
  if (!Number.isInteger(maxAgeDays) || maxAgeDays <= 0) {
    return { staleItem: null, errors: [`${label}: maxAgeDays must be a positive integer.`] };
  }
  const ageDays = Math.floor((context.asOfMs - syncedMs) / MS_PER_DAY);
  if (ageDays <= maxAgeDays) return { staleItem: null, errors: [] };
  return {
    staleItem: { id: entry.id, localPath: entry.localPath, ageDays, maxAgeDays, syncedAt: entry.syncedAt },
    errors: [],
  };
}

function verifyLocalContractEntry(root, entry, context) {
  const label = entry?.id ?? entry?.localPath ?? "<unnamed>";
  const errors = validateEntryFields(entry, label);
  const localPath = resolveWithinRoot(root, entry.localPath);
  if (!localPath) {
    return { actualSha256: null, staleItem: null, errors: [...errors, `${label}: unsafe or invalid localPath '${String(entry.localPath)}'.`] };
  }
  if (!existsSync(localPath)) {
    return { actualSha256: null, staleItem: null, errors: [...errors, `${label}: missing vendored contract file '${String(entry.localPath)}'.`] };
  }
  const content = readFileSync(localPath);
  const actualSha256 = createHash("sha256").update(content).digest("hex");
  if (actualSha256 !== entry.sha256) {
    errors.push(`${label}: SHA-256 drift in ${entry.localPath} (expected ${entry.sha256}, got ${actualSha256}).`);
  }
  if (content.length !== entry.bytes) {
    errors.push(`${label}: byte length drift in ${entry.localPath} (expected ${entry.bytes}, got ${content.length}).`);
  }
  errors.push(...verifyCompanionProvenance(root, entry, label));
  const staleness = checkEntryStaleness(entry, label, context);
  errors.push(...staleness.errors);
  return { actualSha256, staleItem: staleness.staleItem, errors };
}

function buildUpstreamUrl(entry, upstreamRef) {
  if (!REPO_RE.test(entry.sourceRepository)) return null;
  if (typeof entry.sourcePath !== "string" || entry.sourcePath.length === 0 || entry.sourcePath.split("/").includes("..")) {
    return null;
  }
  return `https://raw.githubusercontent.com/${entry.sourceRepository}/${encodeURIComponent(upstreamRef)}/${entry.sourcePath}`;
}

async function checkEntryUpstream(entry, actualSha256, context) {
  const label = entry?.id ?? entry?.localPath ?? "<unnamed>";
  if (!context.checkUpstream || !entry.sourceRepository || !actualSha256) return { verified: false, errors: [] };
  const url = buildUpstreamUrl(entry, context.upstreamRef);
  if (!url) return { verified: false, errors: [`${label}: invalid upstream source coordinates.`] };
  try {
    const response = await context.fetchImpl(url);
    if (!response.ok) {
      return { verified: false, errors: [`${label}: unable to verify upstream ${url} (HTTP ${response.status}).`] };
    }
    const upstreamBytes = Buffer.from(await response.arrayBuffer());
    const upstreamSha256 = createHash("sha256").update(upstreamBytes).digest("hex");
    if (upstreamSha256 !== actualSha256) {
      return {
        verified: false,
        errors: [`${label}: upstream drift in ${entry.localPath} (local ${actualSha256}, upstream ${upstreamSha256} at ${entry.sourceRepository}@${context.upstreamRef}:${entry.sourcePath}).`],
      };
    }
    return { verified: true, errors: [] };
  } catch (error) {
    return { verified: false, errors: [`${label}: failed to fetch upstream ${url}: ${error.message}`] };
  }
}

function loadManifest(root, manifestRelativePath) {
  const manifest = readJson(resolve(root, manifestRelativePath), "contract provenance manifest");
  const errors = [];
  if (manifest.schema !== "honua.contract-provenance-index.v1") {
    errors.push(`Unsupported provenance manifest schema: ${String(manifest.schema)}`);
  }
  if (!Array.isArray(manifest.contracts) || manifest.contracts.length === 0) {
    errors.push("Provenance manifest must declare a non-empty 'contracts' array.");
  }
  return { manifest, errors };
}

function formatStaleErrors(stale) {
  return stale.map((item) =>
    `${item.id}: vendored contract ${item.localPath} is stale (${item.ageDays}d > ${item.maxAgeDays}d threshold; syncedAt=${item.syncedAt}).`);
}

function collectUniqueEntries(contracts) {
  const seenIds = new Set();
  const entries = [];
  const errors = [];
  for (const entry of contracts) {
    const label = entry?.id ?? entry?.localPath ?? "<unnamed>";
    if (!entry?.id || seenIds.has(entry.id)) {
      errors.push(`Duplicate or missing contract id: ${label}`);
      continue;
    }
    seenIds.add(entry.id);
    entries.push(entry);
  }
  return { entries, errors };
}

function verifyAllEntries(root, contracts, context) {
  const { entries, errors } = collectUniqueEntries(contracts);
  const stale = [];
  for (const entry of entries) {
    const outcome = verifyLocalContractEntry(root, entry, context);
    errors.push(...outcome.errors);
    if (outcome.staleItem) stale.push(outcome.staleItem);
  }
  errors.push(...formatStaleErrors(stale));
  return { stale, errors };
}

async function verifyAllEntriesAsync(root, contracts, context) {
  const { entries, errors } = collectUniqueEntries(contracts);
  const stale = [];
  for (const entry of entries) {
    const outcome = verifyLocalContractEntry(root, entry, context);
    errors.push(...outcome.errors);
    const upstream = await checkEntryUpstream(entry, outcome.actualSha256, context);
    errors.push(...upstream.errors);
    // An entry verified byte-identical to upstream has not drifted regardless of syncedAt age.
    if (outcome.staleItem && !upstream.verified) stale.push(outcome.staleItem);
  }
  errors.push(...formatStaleErrors(stale));
  return { stale, errors };
}

function prepareCheck(repoRoot, options) {
  const manifestRelativePath = options.manifestRelativePath ?? "contracts/provenance.v1.json";
  const checkStaleness = options.checkStaleness ?? false;
  const asOfDate = options.asOfDate ?? new Date().toISOString().slice(0, 10);
  const root = resolve(repoRoot);
  const asOfMs = checkStaleness ? parseUtcDate(asOfDate, "asOf") : 0;
  const { manifest, errors: headerErrors } = loadManifest(root, manifestRelativePath);
  const context = {
    checkStaleness,
    asOfMs,
    maxAgeDaysOverride: options.maxAgeDaysOverride,
    checkUpstream: options.checkUpstream ?? false,
    upstreamRef: options.upstreamRef ?? "trunk",
    fetchImpl: options.fetchImpl ?? globalThis.fetch,
  };
  return { root, manifest, headerErrors, context };
}

export function checkContractDrift(repoRoot, options = {}) {
  try {
    const { root, manifest, headerErrors, context } = prepareCheck(repoRoot, options);
    if (!Array.isArray(manifest.contracts) || manifest.contracts.length === 0) {
      return { ok: false, checked: 0, stale: [], errors: headerErrors };
    }
    const { stale, errors: entryErrors } = verifyAllEntries(root, manifest.contracts, context);
    const errors = [...headerErrors, ...entryErrors];
    return { ok: errors.length === 0, checked: manifest.contracts.length, stale, errors };
  } catch (error) {
    return { ok: false, checked: 0, stale: [], errors: [error.message] };
  }
}

export async function checkContractDriftAsync(repoRoot, options = {}) {
  try {
    const { root, manifest, headerErrors, context } = prepareCheck(repoRoot, options);
    if (!Array.isArray(manifest.contracts) || manifest.contracts.length === 0) {
      return { ok: false, checked: 0, stale: [], errors: headerErrors };
    }
    const { stale, errors: entryErrors } = await verifyAllEntriesAsync(root, manifest.contracts, context);
    const errors = [...headerErrors, ...entryErrors];
    return { ok: errors.length === 0, checked: manifest.contracts.length, stale, errors };
  } catch (error) {
    return { ok: false, checked: 0, stale: [], errors: [error.message] };
  }
}

function parseArgs(argv) {
  const options = {
    repoRoot: resolve(fileURLToPath(new URL("..", import.meta.url))),
    checkStaleness: false,
    checkUpstream: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--check-staleness") options.checkStaleness = true;
    else if (arg === "--check-upstream") options.checkUpstream = true;
    else if (arg === "--upstream-ref") options.upstreamRef = argv[++i];
    else if (arg === "--repo-root") options.repoRoot = resolve(argv[++i]);
    else if (arg === "--manifest") options.manifestRelativePath = argv[++i];
    else if (arg === "--as-of") options.asOfDate = argv[++i];
    else if (arg === "--max-age-days") options.maxAgeDaysOverride = Number(argv[++i]);
    else throw new Error(`Unknown argument: ${arg}`);
  }
  return options;
}

const invokedPath = process.argv[1] ? resolve(process.argv[1]) : undefined;
if (invokedPath === fileURLToPath(import.meta.url)) {
  try {
    const options = parseArgs(process.argv.slice(2));
    const result = options.checkUpstream
      ? await checkContractDriftAsync(options.repoRoot, options)
      : checkContractDrift(options.repoRoot, options);
    console.log(JSON.stringify(result, null, 2));
    process.exitCode = result.ok ? 0 : 1;
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
