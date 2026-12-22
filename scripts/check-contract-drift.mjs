#!/usr/bin/env node
import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import { resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const SHA256_RE = /^[0-9a-f]{64}$/;
const SHA1_RE = /^[0-9a-f]{40}$/;
const DATE_RE = /^\d{4}-\d{2}-\d{2}$/;
const MS_PER_DAY = 24 * 60 * 60 * 1000;

function resolveWithinRoot(root, relativePath) {
  if (typeof relativePath !== "string" || relativePath.length === 0 || relativePath.startsWith("/")) {
    return null;
  }
  const resolved = resolve(root, relativePath);
  return resolved.startsWith(`${root}${sep}`) ? resolved : null;
}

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

export function checkContractDrift(repoRoot, {
  manifestRelativePath = "contracts/provenance.v1.json",
  checkStaleness = false,
  asOfDate = new Date().toISOString().slice(0, 10),
  maxAgeDaysOverride,
} = {}) {
  const root = resolve(repoRoot);
  const errors = [];
  const stale = [];
  let asOfMs;

  if (checkStaleness) {
    try {
      asOfMs = parseUtcDate(asOfDate, "asOf");
    } catch (error) {
      return { ok: false, checked: 0, stale: [], errors: [error.message] };
    }
  }

  let manifest;
  try {
    manifest = readJson(resolve(root, manifestRelativePath), "contract provenance manifest");
  } catch (error) {
    return { ok: false, checked: 0, stale: [], errors: [error.message] };
  }

  if (manifest.schema !== "honua.contract-provenance-index.v1") {
    errors.push(`Unsupported provenance manifest schema: ${String(manifest.schema)}`);
  }
  if (!Array.isArray(manifest.contracts) || manifest.contracts.length === 0) {
    errors.push("Provenance manifest must declare a non-empty 'contracts' array.");
    return { ok: false, checked: 0, stale: [], errors };
  }

  const seenIds = new Set();
  for (const entry of manifest.contracts) {
    const label = entry?.id ?? entry?.localPath ?? "<unnamed>";
    if (!entry?.id || seenIds.has(entry.id)) {
      errors.push(`Duplicate or missing contract id: ${label}`);
      continue;
    }
    seenIds.add(entry.id);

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

    const localPath = resolveWithinRoot(root, entry.localPath);
    if (!localPath) {
      errors.push(`${label}: unsafe or invalid localPath '${String(entry.localPath)}'.`);
      continue;
    }
    if (!existsSync(localPath)) {
      errors.push(`${label}: missing vendored contract file '${String(entry.localPath)}'.`);
      continue;
    }

    const content = readFileSync(localPath);
    const actualSha256 = createHash("sha256").update(content).digest("hex");
    if (actualSha256 !== entry.sha256) {
      errors.push(
        `${label}: SHA-256 drift in ${entry.localPath} (expected ${entry.sha256}, got ${actualSha256}).`,
      );
    }
    if (content.length !== entry.bytes) {
      errors.push(
        `${label}: byte length drift in ${entry.localPath} (expected ${entry.bytes}, got ${content.length}).`,
      );
    }

    if (entry.provenanceFile) {
      try {
        const companionPath = resolveWithinRoot(root, entry.provenanceFile);
        if (!companionPath) {
          errors.push(`${label}: unsafe or invalid provenanceFile '${String(entry.provenanceFile)}'.`);
          continue;
        }
        const companion = readJson(companionPath, `${label} provenance file`);
        if (companion.sha256 !== entry.sha256) {
          errors.push(`${label}: companion ${entry.provenanceFile} sha256 does not match manifest.`);
        }
        if (companion.sourceCommit !== entry.sourceCommit) {
          errors.push(`${label}: companion ${entry.provenanceFile} sourceCommit does not match manifest.`);
        }
        if (companion.sourcePath !== entry.sourcePath) {
          errors.push(`${label}: companion ${entry.provenanceFile} sourcePath does not match manifest.`);
        }
        if (entry.sourceRepository && companion.sourceRepository !== entry.sourceRepository) {
          errors.push(`${label}: companion ${entry.provenanceFile} sourceRepository does not match manifest.`);
        }
        if (entry.canonicalUrl && companion.canonicalUrl !== entry.canonicalUrl) {
          errors.push(`${label}: companion ${entry.provenanceFile} canonicalUrl does not match manifest.`);
        }
      } catch (error) {
        errors.push(`${label}: ${error.message}`);
      }
    }

    if (checkStaleness) {
      try {
        const syncedMs = parseUtcDate(entry.syncedAt, `${label} syncedAt`);
        const maxAgeDays = maxAgeDaysOverride ?? entry.maxAgeDays;
        if (!Number.isInteger(maxAgeDays) || maxAgeDays <= 0) {
          errors.push(`${label}: maxAgeDays must be a positive integer.`);
        } else {
          const ageDays = Math.floor((asOfMs - syncedMs) / MS_PER_DAY);
          if (ageDays > maxAgeDays) {
            stale.push({ id: entry.id, localPath: entry.localPath, ageDays, maxAgeDays, syncedAt: entry.syncedAt });
          }
        }
      } catch (error) {
        errors.push(error.message);
      }
    }
  }

  if (checkStaleness && stale.length > 0) {
    for (const item of stale) {
      errors.push(
        `${item.id}: vendored contract ${item.localPath} is stale (${item.ageDays}d > ${item.maxAgeDays}d threshold; syncedAt=${item.syncedAt}).`,
      );
    }
  }

  return {
    ok: errors.length === 0,
    checked: manifest.contracts.length,
    stale,
    errors,
  };
}

function parseArgs(argv) {
  const options = {
    repoRoot: resolve(fileURLToPath(new URL("..", import.meta.url))),
    checkStaleness: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--check-staleness") options.checkStaleness = true;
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
    const result = checkContractDrift(options.repoRoot, options);
    console.log(JSON.stringify(result, null, 2));
    process.exitCode = result.ok ? 0 : 1;
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
