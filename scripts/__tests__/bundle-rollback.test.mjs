import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { createServer } from "node:http";
import { mkdtemp, mkdir, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

import { startStaticBundleServer } from "../../e2e/playwright/static-bundle-server.mjs";
import {
  checkServerCompatibility,
  isEntrypointCacheHeaderSafe,
  verifyBundleManifest,
  verifyOriginCachePolicy,
} from "../verify-bundle-rollback.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const metadataScript = join(root, "scripts/write-build-metadata.mjs");
const verifyScript = join(root, "scripts/verify-bundle-rollback.mjs");

function sha256(content) {
  return createHash("sha256").update(content).digest("hex");
}

async function createBundleFixture(dir, version, commit, hashedAssetName) {
  await mkdir(join(dir, "_framework"), { recursive: true });
  const indexHtml = '<base href="/console/"><script src="_framework/blazor.webassembly.js"></script>';
  const configJson = '{"apiBaseUrl":"/"}';
  const blazorJs = `// runtime ${version}`;
  const hashedWasm = `wasm-${version}`;
  const bootJson = JSON.stringify({
    resources: {
      wasmNative: { [hashedAssetName]: `sha256-${sha256(hashedWasm)}` },
    },
  });
  await writeFile(join(dir, "index.html"), indexHtml);
  await writeFile(join(dir, "config.json"), configJson);
  await writeFile(join(dir, "_framework/blazor.webassembly.js"), blazorJs);
  await writeFile(join(dir, `_framework/${hashedAssetName}`), hashedWasm);
  await writeFile(join(dir, "_framework/blazor.boot.json"), bootJson);
  const manifest = {
    format: "honua.console-bundle-metadata/v1",
    name: "honua-console",
    version,
    commit,
    contracts: { admin: "v1" },
    schemas: { "diagnostic-bundle": "1.0" },
    assetHashes: {
      "index.html": sha256(indexHtml),
      "config.json": sha256(configJson),
      "_framework/blazor.webassembly.js": sha256(blazorJs),
      [`_framework/${hashedAssetName}`]: sha256(hashedWasm),
    },
  };
  await writeFile(join(dir, "version.json"), `${JSON.stringify(manifest, null, 2)}\n`);
  return manifest;
}

test("write-build-metadata emits immutable rollback format and contract versions", async () => {
  const out = await mkdtemp(join(tmpdir(), "console-rollback-meta-"));
  try {
    execFileSync(process.execPath, [metadataScript], {
      cwd: root,
      env: {
        ...process.env,
        HONUA_CONSOLE_ARTIFACT_DIR: out,
        HONUA_CONSOLE_COMMIT_SHA: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      },
      stdio: ["ignore", "pipe", "pipe"],
    });
    const metadata = JSON.parse(await readFile(join(out, "version.json"), "utf8"));
    const componentVersions = JSON.parse(await readFile(join(root, "release/component-versions.json"), "utf8"));
    assert.equal(metadata.format, "honua.console-bundle-metadata/v1");
    assert.deepEqual(metadata.contracts, componentVersions.contractVersions);
    assert.deepEqual(metadata.schemas, componentVersions.schemaVersions);
  } finally {
    await rm(out, { recursive: true, force: true });
  }
});

test("bundle manifest verification passes on valid bundle and fails closed on negative fixtures", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-rollback-verify-"));
  const bundleDir = join(tmp, "bundle");
  const manifestPath = join(bundleDir, "version.json");
  const receiptPath = join(tmp, "honua-console-0.2.0.zip.json");
  try {
    await createBundleFixture(bundleDir, "0.2.0", "b".repeat(40), "dotnet.new12345.wasm");
    await writeFile(receiptPath, JSON.stringify({
      asset: "honua-console-0.2.0.zip",
      version: "0.2.0",
      sha256: "c".repeat(64),
    }));

    const ok = verifyBundleManifest(bundleDir, manifestPath, { receiptPath, expectedVersion: "0.2.0" });
    assert.equal(ok.ok, true, ok.errors.join("; "));
    assert.equal(ok.version, "0.2.0");

    const missingManifest = spawnSync(process.execPath, [
      verifyScript, "--bundle", bundleDir, "--manifest", join(tmp, "does-not-exist.json"),
    ], { encoding: "utf8" });
    assert.notEqual(missingManifest.status, 0);

    const wrongVersion = verifyBundleManifest(bundleDir, manifestPath, { expectedVersion: "0.1.0" });
    assert.equal(wrongVersion.ok, false);
    assert.match(wrongVersion.errors.join("\n"), /version mismatch/i);

    await writeFile(join(bundleDir, "_framework/dotnet.new12345.wasm"), "tampered-bytes");
    const tampered = spawnSync(process.execPath, [
      verifyScript, "--bundle", bundleDir, "--manifest", manifestPath,
    ], { encoding: "utf8" });
    assert.notEqual(tampered.status, 0);
    assert.match(tampered.stdout, /Asset hash mismatch/);

    await rm(join(bundleDir, "_framework/dotnet.new12345.wasm"));
    const missingAsset = verifyBundleManifest(bundleDir, manifestPath);
    assert.equal(missingAsset.ok, false);
    assert.match(missingAsset.errors.join("\n"), /Missing manifest asset/);
    assert.match(missingAsset.errors.join("\n"), /Boot manifest references missing asset/);

    const traversalManifest = JSON.parse(await readFile(manifestPath, "utf8"));
    traversalManifest.assetHashes["../../etc/passwd"] = "d".repeat(64);
    await writeFile(manifestPath, JSON.stringify(traversalManifest));
    const traversal = verifyBundleManifest(bundleDir, manifestPath);
    assert.equal(traversal.ok, false);
    assert.match(traversal.errors.join("\n"), /Unsafe manifest asset path/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("N and N-1 compatibility matrix allows matching major contracts and rejects mismatches", () => {
  const currentConsole = { version: "0.2.0", contracts: { admin: "v1" } };
  const previousConsole = { version: "0.1.0", contracts: { admin: "v1" } };
  const currentServer = { data: { version: "2.2.0", contractVersions: { admin: "v1" } } };
  const previousServer = { data: { version: "2.1.0", contractVersions: { admin: "v1" } } };
  const breakingServer = { data: { version: "3.0.0", contractVersions: { admin: "v2" } } };
  const missingContractServer = { data: { version: "2.0.0" } };

  assert.equal(checkServerCompatibility(currentConsole, currentServer).compatible, true);
  assert.equal(checkServerCompatibility(previousConsole, currentServer).compatible, true);
  assert.equal(checkServerCompatibility(currentConsole, previousServer).compatible, true);

  const mismatch = checkServerCompatibility(currentConsole, breakingServer);
  assert.equal(mismatch.compatible, false);
  assert.equal(mismatch.status, "mismatch");
  assert.match(mismatch.reason, /Incompatible admin contract major version/);

  const missing = checkServerCompatibility(currentConsole, missingContractServer);
  assert.equal(missing.compatible, false);
  assert.match(missing.reason, /does not declare admin contract/);
});

test("cache policy check accepts no-store revert and rejects immutable entrypoints or HTML asset fallback", async () => {
  assert.equal(isEntrypointCacheHeaderSafe("no-store"), true);
  assert.equal(isEntrypointCacheHeaderSafe("no-cache, must-revalidate"), true);
  assert.equal(isEntrypointCacheHeaderSafe("public, max-age=31536000, immutable"), false);
  assert.equal(isEntrypointCacheHeaderSafe(""), false);

  const tmp = await mkdtemp(join(tmpdir(), "console-rollback-http-"));
  const currentDir = join(tmp, "v2");
  const previousDir = join(tmp, "v1");
  try {
    await createBundleFixture(currentDir, "0.2.0", "2".repeat(40), "dotnet.v2hash00.wasm");
    await createBundleFixture(previousDir, "0.1.0", "1".repeat(40), "dotnet.v1hash00.wasm");

    const currentServer = await startStaticBundleServer(currentDir, 0);
    const port = currentServer.address().port;
    const origin = `http://127.0.0.1:${port}`;
    try {
      const before = await verifyOriginCachePolicy(origin, {
        missingAssetPath: "/console/_framework/dotnet.v1hash00.wasm",
      });
      assert.equal(before.ok, true, before.errors.join("; "));
      assert.equal((await (await fetch(`${origin}/console/version.json`)).json()).version, "0.2.0");
    } finally {
      await new Promise(resolveClose => currentServer.close(resolveClose));
    }

    const revertedServer = await startStaticBundleServer(previousDir, port);
    try {
      const after = await verifyOriginCachePolicy(origin, {
        missingAssetPath: "/console/_framework/dotnet.v2hash00.wasm",
      });
      assert.equal(after.ok, true, after.errors.join("; "));
      assert.equal((await (await fetch(`${origin}/console/version.json`)).json()).version, "0.1.0");
    } finally {
      await new Promise(resolveClose => revertedServer.close(resolveClose));
    }

    const badCacheServer = createServer((req, res) => {
      if (req.url === "/console/index.html") {
        res.writeHead(200, { "Cache-Control": "public, max-age=31536000, immutable", "Content-Type": "text/html" });
        res.end("<html></html>");
        return;
      }
      if (req.url === "/console/config.json") {
        res.writeHead(200, { "Cache-Control": "no-store", "Content-Type": "application/json" });
        res.end("{}");
        return;
      }
      res.writeHead(200, { "Content-Type": "text/html" });
      res.end("<html>stale fallback</html>");
    });
    await new Promise(accept => badCacheServer.listen(0, "127.0.0.1", accept));
    try {
      const bad = await verifyOriginCachePolicy(`http://127.0.0.1:${badCacheServer.address().port}`);
      assert.equal(bad.ok, false);
      assert.match(bad.errors.join("\n"), /index\.html must use Cache-Control/);
      assert.match(bad.errors.join("\n"), /returned HTTP 200; expected 404/);
      assert.match(bad.errors.join("\n"), /returned HTML fallback/);
    } finally {
      await new Promise(resolveClose => badCacheServer.close(resolveClose));
    }
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});
