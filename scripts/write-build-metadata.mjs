#!/usr/bin/env node
// Standalone build-metadata writer. The Blazor Web host exposes the same
// schema at `/version.json`; this script writes a copy next to or inside the
// published artifact so release-promotion and rollback tooling can verify
// immutable metadata and asset digests without rebuilding.

import { execSync } from "node:child_process";
import { createHash } from "node:crypto";
import { mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..");
const webProject = readFileSync(resolve(repoRoot, "src/Honua.Console.Web/Honua.Console.Web.csproj"), "utf8");
const fallbackVersion = webProject.match(/<Version>([^<]+)<\/Version>/)?.[1]?.trim() ?? "unknown";
const version = process.env.HONUA_CONSOLE_BUNDLE_VERSION?.trim() || fallbackVersion;
const consoleAreas = JSON.parse(readFileSync(resolve(repoRoot, "config/console-areas.json"), "utf8"));
const componentVersions = JSON.parse(readFileSync(resolve(repoRoot, "release/component-versions.json"), "utf8"));
const EXCLUDED_FROM_HASHES = new Set(["version.json", "config.json.gz", "config.json.br"]);

function readGit(args) {
  try {
    return execSync(`git ${args.join(" ")}`, { cwd: repoRoot, stdio: ["ignore", "pipe", "ignore"] })
      .toString()
      .trim();
  } catch {
    return "unknown";
  }
}

function collectAssetHashes(dir, baseDir = dir) {
  const hashes = {};
  for (const entry of readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
    const fullPath = resolve(dir, entry.name);
    if (entry.isDirectory()) {
      Object.assign(hashes, collectAssetHashes(fullPath, baseDir));
      continue;
    }
    if (!entry.isFile()) continue;
    const relPath = relative(baseDir, fullPath).replaceAll("\\", "/");
    if (EXCLUDED_FROM_HASHES.has(relPath)) continue;
    hashes[relPath] = createHash("sha256").update(readFileSync(fullPath)).digest("hex");
  }
  return hashes;
}

const sha = process.env.HONUA_CONSOLE_COMMIT_SHA ?? readGit(["rev-parse", "HEAD"]);
const ref = process.env.HONUA_CONSOLE_REF ?? readGit(["rev-parse", "--abbrev-ref", "HEAD"]);
const outDir = process.env.HONUA_CONSOLE_ARTIFACT_DIR
  ? resolve(repoRoot, process.env.HONUA_CONSOLE_ARTIFACT_DIR)
  : resolve(repoRoot, "artifacts/honua-console-web");
mkdirSync(outDir, { recursive: true });

const metadata = {
  format: "honua.console-bundle-metadata/v1",
  name: "honua-console",
  version,
  commit: sha,
  shortCommit: sha.slice(0, 12),
  ref,
  builtAt: process.env.HONUA_CONSOLE_BUILT_AT ?? new Date().toISOString(),
  contracts: componentVersions.contractVersions ?? {},
  schemas: componentVersions.schemaVersions ?? {},
  legacy: {
    portal: process.env.HONUA_CONSOLE_LEGACY_PORTAL_STATUS ?? "active",
    admin: process.env.HONUA_CONSOLE_LEGACY_ADMIN_STATUS ?? "active",
  },
  areas: consoleAreas,
};

if (process.env.HONUA_CONSOLE_INCLUDE_ASSET_HASHES === "1") {
  metadata.assetHashes = collectAssetHashes(outDir);
}

const outPath = resolve(outDir, "version.json");
writeFileSync(outPath, `${JSON.stringify(metadata, null, 2)}\n`);
process.stdout.write(`${outPath}\n`);
