#!/usr/bin/env node
import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { resolveWithinRoot } from "./lib/path-guard.mjs";

const REQUIRED_ENTRYPOINTS = ["index.html", "config.json", "_framework/blazor.webassembly.js"];
const BOOT_RESOURCE_SECTIONS = ["coreAssembly", "assembly", "jsModuleRuntime", "jsModuleNative", "wasmNative"];
const SHA256_RE = /^[0-9a-f]{64}$/;
const SHA1_RE = /^[0-9a-f]{40}$/;
const CONTRACT_MAJOR_RE = /^v([0-9]+)$/;
const HTTP_NOT_FOUND = 404;
const UNHASHED_ENTRYPOINTS = [
  "/console/index.html",
  "/console/config.json",
  "/console/version.json",
  "/console/_framework/blazor.boot.json",
];
const OPTIONAL_ENTRYPOINTS = new Set([
  "/console/version.json",
  "/console/_framework/blazor.boot.json",
]);

function sha256File(filePath) {
  return createHash("sha256").update(readFileSync(filePath)).digest("hex");
}

function readJson(filePath, label) {
  if (!existsSync(filePath)) {
    throw new Error(`Missing ${label}: ${filePath}`);
  }
  try {
    return JSON.parse(readFileSync(filePath, "utf8"));
  } catch (error) {
    throw new Error(`Invalid JSON in ${label} (${filePath}): ${error.message}`);
  }
}

function validateManifestMetadata(manifest, expectedVersion) {
  const errors = [];
  if (manifest.format !== "honua.console-bundle-metadata/v1") {
    errors.push(`Unsupported bundle manifest format: ${String(manifest.format)}`);
  }
  if (typeof manifest.version !== "string" || manifest.version.trim().length === 0) {
    errors.push("Bundle manifest is missing non-empty 'version'.");
  }
  if (expectedVersion && manifest.version !== expectedVersion) {
    errors.push(`Bundle version mismatch: manifest has '${manifest.version}', expected '${expectedVersion}'.`);
  }
  if (typeof manifest.commit !== "string" || !SHA1_RE.test(manifest.commit)) {
    errors.push(`Bundle manifest 'commit' must be a 40-character lowercase SHA, got '${String(manifest.commit)}'.`);
  }
  if (!manifest.contracts || typeof manifest.contracts !== "object" || !manifest.contracts.admin) {
    errors.push("Bundle manifest must declare 'contracts.admin'.");
  }
  return errors;
}

function verifySingleAssetHash(resolvedDir, relativePath, expectedHash) {
  if (typeof expectedHash !== "string" || !SHA256_RE.test(expectedHash)) {
    return `Invalid SHA-256 digest for '${relativePath}': '${String(expectedHash)}'.`;
  }
  const assetPath = resolveWithinRoot(resolvedDir, relativePath);
  if (!assetPath) {
    return `Unsafe manifest asset path: '${relativePath}'.`;
  }
  if (!existsSync(assetPath)) {
    return `Missing manifest asset: ${relativePath}`;
  }
  const actualHash = sha256File(assetPath);
  if (actualHash !== expectedHash) {
    return `Asset hash mismatch for '${relativePath}': expected ${expectedHash}, got ${actualHash}.`;
  }
  return null;
}

function verifyManifestAssets(resolvedDir, assetHashes) {
  if (!assetHashes || typeof assetHashes !== "object" || Array.isArray(assetHashes)) {
    return ["Bundle manifest must include a non-empty 'assetHashes' object."];
  }
  const errors = REQUIRED_ENTRYPOINTS
    .filter(entrypoint => !Object.hasOwn(assetHashes, entrypoint))
    .map(entrypoint => `Bundle manifest 'assetHashes' is missing required entrypoint '${entrypoint}'.`);
  const hashErrors = Object.entries(assetHashes)
    .map(([relativePath, expectedHash]) => verifySingleAssetHash(resolvedDir, relativePath, expectedHash))
    .filter(Boolean);
  return [...errors, ...hashErrors];
}

function verifyBootSection(frameworkDir, entries) {
  if (!entries || typeof entries !== "object") return [];
  const errors = [];
  for (const name of Object.keys(entries)) {
    const filePath = resolveWithinRoot(frameworkDir, name);
    if (!filePath) {
      errors.push(`Boot manifest contains unsafe asset path: '${name}'.`);
    } else if (!existsSync(filePath)) {
      errors.push(`Boot manifest references missing asset: _framework/${name}`);
    }
  }
  return errors;
}

function verifyBootManifest(resolvedDir) {
  const bootConfigPath = resolve(resolvedDir, "_framework/blazor.boot.json");
  if (!existsSync(bootConfigPath)) return [];
  try {
    const resources = readJson(bootConfigPath, "blazor.boot.json")?.resources ?? {};
    const frameworkDir = resolve(resolvedDir, "_framework");
    return BOOT_RESOURCE_SECTIONS.flatMap(section => verifyBootSection(frameworkDir, resources[section]));
  } catch (error) {
    return [error.message];
  }
}

function verifyReceipt(receiptPath, manifestVersion, archivePath) {
  if (!receiptPath) return [];
  const errors = [];
  try {
    const receipt = readJson(resolve(receiptPath), "bundle receipt");
    if (receipt.version !== manifestVersion) {
      errors.push(`Receipt version '${receipt.version}' does not match manifest version '${manifestVersion}'.`);
    }
    if (typeof receipt.sha256 !== "string" || !SHA256_RE.test(receipt.sha256)) {
      errors.push("Receipt 'sha256' must be a 64-character lowercase hex digest.");
    } else if (archivePath) {
      const actualDigest = sha256File(resolve(archivePath));
      if (actualDigest !== receipt.sha256) {
        errors.push(`Archive SHA-256 mismatch: expected ${receipt.sha256}, got ${actualDigest}.`);
      }
    }
    if (typeof receipt.asset !== "string" || receipt.asset.length === 0) {
      errors.push("Receipt is missing 'asset'.");
    }
  } catch (error) {
    errors.push(error.message);
  }
  return errors;
}

export function verifyBundleManifest(bundleDir, manifestPath, { receiptPath, archivePath, expectedVersion } = {}) {
  const resolvedDir = resolve(bundleDir);
  if (!existsSync(resolvedDir)) {
    return { ok: false, errors: [`Bundle directory does not exist: ${resolvedDir}`] };
  }

  let manifest;
  try {
    manifest = readJson(resolve(manifestPath), "bundle manifest");
  } catch (error) {
    return { ok: false, errors: [error.message] };
  }

  const missingEntrypoints = REQUIRED_ENTRYPOINTS
    .filter(entrypoint => !existsSync(resolve(resolvedDir, entrypoint)))
    .map(entrypoint => `Missing required entrypoint: ${entrypoint}`);

  const errors = [
    ...validateManifestMetadata(manifest, expectedVersion),
    ...missingEntrypoints,
    ...verifyManifestAssets(resolvedDir, manifest.assetHashes),
    ...verifyBootManifest(resolvedDir),
    ...verifyReceipt(receiptPath, manifest.version, archivePath),
  ];

  return { ok: errors.length === 0, version: manifest.version ?? null, errors };
}

function parseContractMajor(value) {
  if (typeof value !== "string") return null;
  const match = CONTRACT_MAJOR_RE.exec(value.trim());
  return match ? Number(match[1]) : null;
}

function resolveServerAdminContract(serverData) {
  const serverContracts = serverData.contractVersions ?? serverData.contracts ?? null;
  return serverContracts?.admin ?? serverData.adminApiVersion ?? serverData.apiVersion ?? null;
}

function mismatchResult(reason) {
  return { compatible: false, status: "mismatch", reason };
}

export function checkServerCompatibility(consoleManifest, serverVersionPayload) {
  const requiredAdmin = consoleManifest?.contracts?.admin;
  if (!requiredAdmin) {
    return mismatchResult("Console bundle manifest does not declare contracts.admin.");
  }
  const serverData = serverVersionPayload?.data ?? serverVersionPayload ?? {};
  const serverApiVersion = resolveServerAdminContract(serverData);
  if (!serverApiVersion) {
    return mismatchResult(
      `Server version payload does not declare admin contract compatibility (Console requires '${requiredAdmin}').`,
    );
  }
  const requiredMajor = parseContractMajor(requiredAdmin);
  const serverMajor = parseContractMajor(serverApiVersion);
  if (requiredMajor === null || serverMajor === null) {
    return mismatchResult(`Unrecognized contract version format (Console '${requiredAdmin}', server '${serverApiVersion}').`);
  }
  if (requiredMajor !== serverMajor) {
    return mismatchResult(
      `Incompatible admin contract major version: Console requires '${requiredAdmin}', server exposes '${serverApiVersion}'.`,
    );
  }
  return {
    compatible: true,
    status: "compatible",
    consoleVersion: consoleManifest.version ?? null,
    serverVersion: serverData.version ?? null,
    contract: requiredAdmin,
  };
}

export function isEntrypointCacheHeaderSafe(headerValue) {
  if (!headerValue || typeof headerValue !== "string") return false;
  const normalized = headerValue.toLowerCase();
  if (normalized.includes("immutable")) return false;
  return normalized.includes("no-store") || normalized.includes("no-cache");
}

async function checkEntrypointCache(base, path, fetchImpl) {
  const response = await fetchImpl(`${base}${path}`);
  if (response.status === HTTP_NOT_FOUND && OPTIONAL_ENTRYPOINTS.has(path)) return null;
  if (!response.ok) return `Entrypoint ${path} returned HTTP ${response.status}.`;
  const cacheControl = response.headers.get("cache-control");
  if (!isEntrypointCacheHeaderSafe(cacheControl)) {
    return `Entrypoint ${path} must use Cache-Control no-store or no-cache (got '${cacheControl ?? ""}').`;
  }
  return null;
}

async function checkMissingAsset(base, missingAssetPath, fetchImpl) {
  const response = await fetchImpl(`${base}${missingAssetPath}`, { headers: { accept: "*/*" } });
  const errors = [];
  if (response.status !== HTTP_NOT_FOUND) {
    errors.push(`Missing hashed asset ${missingAssetPath} returned HTTP ${response.status}; expected 404.`);
  }
  const contentType = (response.headers.get("content-type") ?? "").toLowerCase();
  if (contentType.includes("text/html")) {
    errors.push(`Missing hashed asset ${missingAssetPath} returned HTML fallback instead of an error.`);
  }
  return errors;
}

export async function verifyOriginCachePolicy(origin, {
  entrypoints = UNHASHED_ENTRYPOINTS,
  missingAssetPath = "/console/_framework/nonexistent.00000000.wasm",
  fetchImpl = fetch,
} = {}) {
  const base = origin.replace(/\/+$/, "");
  const errors = [];
  for (const path of entrypoints) {
    const error = await checkEntrypointCache(base, path, fetchImpl);
    if (error) errors.push(error);
  }
  errors.push(...await checkMissingAsset(base, missingAssetPath, fetchImpl));
  return { ok: errors.length === 0, errors };
}

function parseArgs(argv) {
  const flags = {
    "--bundle": "bundle",
    "--manifest": "manifest",
    "--receipt": "receipt",
    "--archive": "archive",
    "--expected-version": "expectedVersion",
    "--server-version": "serverVersion",
    "--check-origin": "checkOrigin",
    "--missing-asset": "missingAsset",
  };
  const options = {};
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--check-compat") options.checkCompat = true;
    else if (flags[arg]) options[flags[arg]] = argv[++i];
    else throw new Error(`Unknown argument: ${arg}`);
  }
  return options;
}

async function runCli(options) {
  if (options.checkOrigin) {
    const result = await verifyOriginCachePolicy(options.checkOrigin, {
      missingAssetPath: options.missingAsset ?? "/console/_framework/nonexistent.00000000.wasm",
    });
    return { result, ok: result.ok };
  }
  if (options.checkCompat) {
    if (!options.manifest || !options.serverVersion) {
      throw new Error("--check-compat requires --manifest and --server-version.");
    }
    const manifest = readJson(resolve(options.manifest), "bundle manifest");
    const serverPayload = /^https?:\/\//.test(options.serverVersion)
      ? await (await fetch(options.serverVersion)).json()
      : readJson(resolve(options.serverVersion), "server version payload");
    const result = checkServerCompatibility(manifest, serverPayload);
    return { result, ok: result.compatible };
  }
  if (options.bundle && options.manifest) {
    const result = verifyBundleManifest(options.bundle, options.manifest, {
      receiptPath: options.receipt,
      archivePath: options.archive,
      expectedVersion: options.expectedVersion,
    });
    return { result, ok: result.ok };
  }
  throw new Error("Specify (--bundle and --manifest), (--check-compat --manifest --server-version), or (--check-origin).");
}

const invokedPath = process.argv[1] ? resolve(process.argv[1]) : undefined;
if (invokedPath === fileURLToPath(import.meta.url)) {
  try {
    const { result, ok } = await runCli(parseArgs(process.argv.slice(2)));
    console.log(JSON.stringify(result, null, 2));
    process.exitCode = ok ? 0 : 1;
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
