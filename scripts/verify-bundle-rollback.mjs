#!/usr/bin/env node
import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import { resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const REQUIRED_ENTRYPOINTS = ["index.html", "config.json", "_framework/blazor.webassembly.js"];
const SHA256_RE = /^[0-9a-f]{64}$/;
const SHA1_RE = /^[0-9a-f]{40}$/;
const CONTRACT_MAJOR_RE = /^v([0-9]+)$/;
const UNHASHED_ENTRYPOINTS = [
  "/console/index.html",
  "/console/config.json",
  "/console/version.json",
];

function resolveWithinRoot(root, relativePath) {
  if (typeof relativePath !== "string" || relativePath.length === 0 || relativePath.startsWith("/")) {
    return null;
  }
  const resolved = resolve(root, relativePath);
  return resolved.startsWith(`${root}${sep}`) ? resolved : null;
}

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

export function verifyBundleManifest(bundleDir, manifestPath, { receiptPath, expectedVersion } = {}) {
  const errors = [];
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

  for (const entrypoint of REQUIRED_ENTRYPOINTS) {
    if (!existsSync(resolve(resolvedDir, entrypoint))) {
      errors.push(`Missing required entrypoint: ${entrypoint}`);
    }
  }

  if (manifest.assetHashes !== undefined) {
    if (!manifest.assetHashes || typeof manifest.assetHashes !== "object") {
      errors.push("Bundle manifest 'assetHashes' must be an object when present.");
    } else {
      for (const [relativePath, expectedHash] of Object.entries(manifest.assetHashes)) {
        if (typeof expectedHash !== "string" || !SHA256_RE.test(expectedHash)) {
          errors.push(`Invalid SHA-256 digest for '${relativePath}': '${String(expectedHash)}'.`);
          continue;
        }
        const assetPath = resolveWithinRoot(resolvedDir, relativePath);
        if (!assetPath) {
          errors.push(`Unsafe manifest asset path: '${relativePath}'.`);
          continue;
        }
        if (!existsSync(assetPath)) {
          errors.push(`Missing manifest asset: ${relativePath}`);
          continue;
        }
        const actualHash = sha256File(assetPath);
        if (actualHash !== expectedHash) {
          errors.push(`Asset hash mismatch for '${relativePath}': expected ${expectedHash}, got ${actualHash}.`);
        }
      }
    }
  }

  const bootConfigPath = resolve(resolvedDir, "_framework/blazor.boot.json");
  if (existsSync(bootConfigPath)) {
    try {
      const boot = readJson(bootConfigPath, "blazor.boot.json");
      const resources = boot?.resources ?? {};
      for (const section of ["coreAssembly", "assembly", "jsModuleRuntime", "jsModuleNative", "wasmNative"]) {
        const entries = resources[section];
        if (!entries || typeof entries !== "object") continue;
        for (const name of Object.keys(entries)) {
          const filePath = resolveWithinRoot(resolve(resolvedDir, "_framework"), name);
          if (!filePath) {
            errors.push(`Boot manifest contains unsafe asset path: '${name}'.`);
            continue;
          }
          if (!existsSync(filePath)) {
            errors.push(`Boot manifest references missing asset: _framework/${name}`);
          }
        }
      }
    } catch (error) {
      errors.push(error.message);
    }
  }

  if (receiptPath) {
    try {
      const receipt = readJson(resolve(receiptPath), "bundle receipt");
      if (receipt.version !== manifest.version) {
        errors.push(`Receipt version '${receipt.version}' does not match manifest version '${manifest.version}'.`);
      }
      if (typeof receipt.sha256 !== "string" || !SHA256_RE.test(receipt.sha256)) {
        errors.push(`Receipt 'sha256' must be a 64-character lowercase hex digest.`);
      }
      if (typeof receipt.asset !== "string" || receipt.asset.length === 0) {
        errors.push("Receipt is missing 'asset'.");
      }
    } catch (error) {
      errors.push(error.message);
    }
  }

  return { ok: errors.length === 0, version: manifest.version ?? null, errors };
}

function parseContractMajor(value) {
  if (typeof value !== "string") return null;
  const match = CONTRACT_MAJOR_RE.exec(value.trim());
  return match ? Number(match[1]) : null;
}

export function checkServerCompatibility(consoleManifest, serverVersionPayload) {
  const requiredAdmin = consoleManifest?.contracts?.admin;
  if (!requiredAdmin) {
    return {
      compatible: false,
      status: "mismatch",
      reason: "Console bundle manifest does not declare contracts.admin.",
    };
  }
  const serverData = serverVersionPayload?.data ?? serverVersionPayload ?? {};
  const serverContracts = serverData.contractVersions ?? serverData.contracts ?? null;
  const serverApiVersion = serverContracts?.admin ?? serverData.adminApiVersion ?? serverData.apiVersion ?? null;

  if (!serverApiVersion) {
    return {
      compatible: false,
      status: "mismatch",
      reason: `Server version payload does not declare admin contract compatibility (Console requires '${requiredAdmin}').`,
    };
  }

  const requiredMajor = parseContractMajor(requiredAdmin);
  const serverMajor = parseContractMajor(serverApiVersion);
  if (requiredMajor === null || serverMajor === null) {
    return {
      compatible: false,
      status: "mismatch",
      reason: `Unrecognized contract version format (Console '${requiredAdmin}', server '${serverApiVersion}').`,
    };
  }
  if (requiredMajor !== serverMajor) {
    return {
      compatible: false,
      status: "mismatch",
      reason: `Incompatible admin contract major version: Console requires '${requiredAdmin}', server exposes '${serverApiVersion}'.`,
    };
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

export async function verifyOriginCachePolicy(origin, {
  entrypoints = UNHASHED_ENTRYPOINTS,
  missingAssetPath = "/console/_framework/nonexistent.00000000.wasm",
  fetchImpl = fetch,
} = {}) {
  const base = origin.replace(/\/+$/, "");
  const errors = [];

  for (const path of entrypoints) {
    const response = await fetchImpl(`${base}${path}`);
    if (response.status === 404 && path.endsWith("/version.json")) {
      continue;
    }
    if (!response.ok) {
      errors.push(`Entrypoint ${path} returned HTTP ${response.status}.`);
      continue;
    }
    const cacheControl = response.headers.get("cache-control");
    if (!isEntrypointCacheHeaderSafe(cacheControl)) {
      errors.push(`Entrypoint ${path} must use Cache-Control no-store or no-cache (got '${cacheControl ?? ""}').`);
    }
  }

  const missingResponse = await fetchImpl(`${base}${missingAssetPath}`, {
    headers: { accept: "*/*" },
  });
  const missingType = (missingResponse.headers.get("content-type") ?? "").toLowerCase();
  if (missingResponse.status !== 404) {
    errors.push(`Missing hashed asset ${missingAssetPath} returned HTTP ${missingResponse.status}; expected 404.`);
  }
  if (missingType.includes("text/html")) {
    errors.push(`Missing hashed asset ${missingAssetPath} returned HTML fallback instead of an error.`);
  }

  return { ok: errors.length === 0, errors };
}

function parseArgs(argv) {
  const options = {};
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--bundle") options.bundle = argv[++i];
    else if (arg === "--manifest") options.manifest = argv[++i];
    else if (arg === "--receipt") options.receipt = argv[++i];
    else if (arg === "--expected-version") options.expectedVersion = argv[++i];
    else if (arg === "--check-compat") options.checkCompat = true;
    else if (arg === "--server-version") options.serverVersion = argv[++i];
    else if (arg === "--check-origin") options.checkOrigin = argv[++i];
    else if (arg === "--missing-asset") options.missingAsset = argv[++i];
    else throw new Error(`Unknown argument: ${arg}`);
  }
  return options;
}

const invokedPath = process.argv[1] ? resolve(process.argv[1]) : undefined;
if (invokedPath === fileURLToPath(import.meta.url)) {
  try {
    const options = parseArgs(process.argv.slice(2));
    if (options.checkOrigin) {
      const result = await verifyOriginCachePolicy(options.checkOrigin, {
        missingAssetPath: options.missingAsset ?? "/console/_framework/nonexistent.00000000.wasm",
      });
      console.log(JSON.stringify(result, null, 2));
      process.exitCode = result.ok ? 0 : 1;
    } else if (options.checkCompat) {
      if (!options.manifest || !options.serverVersion) {
        throw new Error("--check-compat requires --manifest and --server-version.");
      }
      const manifest = readJson(resolve(options.manifest), "bundle manifest");
      const serverPayload = /^https?:\/\//.test(options.serverVersion)
        ? await (await fetch(options.serverVersion)).json()
        : readJson(resolve(options.serverVersion), "server version payload");
      const result = checkServerCompatibility(manifest, serverPayload);
      console.log(JSON.stringify(result, null, 2));
      process.exitCode = result.compatible ? 0 : 1;
    } else if (options.bundle && options.manifest) {
      const result = verifyBundleManifest(options.bundle, options.manifest, {
        receiptPath: options.receipt,
        expectedVersion: options.expectedVersion,
      });
      console.log(JSON.stringify(result, null, 2));
      process.exitCode = result.ok ? 0 : 1;
    } else {
      throw new Error("Specify (--bundle and --manifest), (--check-compat --manifest --server-version), or (--check-origin).");
    }
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
