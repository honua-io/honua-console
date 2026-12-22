import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { mkdtemp, mkdir, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

import { checkContractDrift, checkContractDriftAsync } from "../check-contract-drift.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const script = join(root, "scripts/check-contract-drift.mjs");

function sha256(text) {
  return createHash("sha256").update(text).digest("hex");
}

async function writeContractFixture(baseDir, entryOverrides = {}) {
  const contractDir = join(baseDir, "contracts/sample");
  await mkdir(contractDir, { recursive: true });
  const content = '{"version":"1.0"}\n';
  const digest = sha256(content);
  const filePath = join(contractDir, "sample.json");
  await writeFile(filePath, content);
  await writeFile(join(contractDir, "sample.provenance.json"), JSON.stringify({
    sourceRepository: "honua-io/honua-server",
    sourceCommit: "a".repeat(40),
    sourcePath: "schemas/sample.json",
    sha256: digest,
  }));
  const entry = {
    id: "sample",
    group: "sample",
    sourceRepository: "honua-io/honua-server",
    sourceCommit: "a".repeat(40),
    sourcePath: "schemas/sample.json",
    localPath: "contracts/sample/sample.json",
    provenanceFile: "contracts/sample/sample.provenance.json",
    sha256: digest,
    bytes: Buffer.byteLength(content),
    syncedAt: "2026-12-01",
    maxAgeDays: 30,
    ...entryOverrides,
  };
  await writeFile(join(baseDir, "contracts/provenance.v1.json"), JSON.stringify({
    schema: "honua.contract-provenance-index.v1",
    contracts: [entry],
  }));
  return filePath;
}

test("repository vendored contracts match their provenance manifests", () => {
  const result = checkContractDrift(root, { checkStaleness: true, asOfDate: "2026-12-22" });
  assert.equal(result.ok, true, result.errors.join("\n"));
  assert.equal(result.checked, 3);
});

test("upstream drift check flags drift, skips age failure for matching entries, and reports HTTP errors", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-upstream-"));
  try {
    await writeContractFixture(tmp, { syncedAt: "2026-12-20", maxAgeDays: 30 });
    const drifted = await checkContractDriftAsync(tmp, {
      checkStaleness: true,
      checkUpstream: true,
      asOfDate: "2026-12-22",
      fetchImpl: async () => new Response('{"version":"2.0"}\n', { status: 200 }),
    });
    assert.equal(drifted.ok, false);
    assert.match(drifted.errors.join("\n"), /upstream drift/);

    const unchanged = await checkContractDriftAsync(tmp, {
      checkStaleness: true,
      checkUpstream: true,
      asOfDate: "2028-01-01",
      fetchImpl: async () => new Response('{"version":"1.0"}\n', { status: 200 }),
    });
    assert.equal(unchanged.ok, true, unchanged.errors.join("\n"));
    assert.deepEqual(unchanged.stale, []);

    const unavailable = await checkContractDriftAsync(tmp, {
      checkUpstream: true,
      fetchImpl: async () => new Response("server error", { status: 500 }),
    });
    assert.equal(unavailable.ok, false);
    assert.match(unavailable.errors.join("\n"), /HTTP 500/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("upstream drift check fetches canonicalUrl when sourceRepository is absent", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-canonical-"));
  try {
    const fetched = [];
    await writeContractFixture(tmp, {
      sourceRepository: undefined,
      canonicalUrl: "https://honua.io/schemas/sample.json",
      provenanceFile: undefined,
    });
    const canonical = await checkContractDriftAsync(tmp, {
      checkUpstream: true,
      fetchImpl: async (url) => {
        fetched.push(url);
        return new Response('{"version":"1.0"}\n', { status: 200 });
      },
    });
    assert.equal(canonical.ok, true, canonical.errors.join("\n"));
    assert.deepEqual(fetched, ["https://honua.io/schemas/sample.json"]);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("drift checker flags staleness and single-byte checksum drift", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-drift-"));
  try {
    const sampleFile = await writeContractFixture(tmp);
    const clean = checkContractDrift(tmp, { checkStaleness: true, asOfDate: "2026-12-20" });
    assert.equal(clean.ok, true, clean.errors.join("\n"));

    const stale = spawnSync(process.execPath, [
      script, "--repo-root", tmp, "--check-staleness", "--as-of", "2027-02-01",
    ], { encoding: "utf8" });
    assert.notEqual(stale.status, 0);
    assert.match(stale.stdout, /stale/i);

    await writeFile(sampleFile, '{"version":"1.1"}\n');
    const drifted = spawnSync(process.execPath, [script, "--repo-root", tmp], { encoding: "utf8" });
    assert.notEqual(drifted.status, 0);
    assert.match(drifted.stdout, /SHA-256 drift/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("drift checker fails closed when a vendored file, manifest, or safe path is invalid", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-missing-"));
  try {
    assert.equal(checkContractDrift(tmp).ok, false);
    await mkdir(join(tmp, "contracts"), { recursive: true });
    await writeContractFixture(tmp, { localPath: "contracts/gone.json", provenanceFile: undefined });
    assert.match(checkContractDrift(tmp).errors.join("\n"), /missing vendored contract file/i);
    await writeContractFixture(tmp, { localPath: "../../etc/passwd", provenanceFile: undefined });
    assert.match(checkContractDrift(tmp).errors.join("\n"), /unsafe or invalid localPath/i);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("drift checker verifies canonicalUrl against companion provenance", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-canonical-"));
  try {
    await mkdir(join(tmp, "contracts"), { recursive: true });
    const content = '{"schema":"ok"}\n';
    const digest = sha256(content);
    await writeFile(join(tmp, "contracts/public.json"), content);
    await writeFile(join(tmp, "contracts/public.provenance.json"), JSON.stringify({
      canonicalUrl: "https://honua.io/schemas/public.json",
      sourceCommit: "a".repeat(40),
      sourcePath: "schemas/public.json",
      sha256: digest,
    }));
    await writeFile(join(tmp, "contracts/provenance.v1.json"), JSON.stringify({
      schema: "honua.contract-provenance-index.v1",
      contracts: [{
        id: "public-canonical",
        canonicalUrl: "https://honua.io/schemas/public.json",
        sourceCommit: "a".repeat(40),
        sourcePath: "schemas/public.json",
        localPath: "contracts/public.json",
        provenanceFile: "contracts/public.provenance.json",
        sha256: digest,
        bytes: Buffer.byteLength(content),
      }],
    }));
    assert.equal(checkContractDrift(tmp).ok, true);
    await writeFile(join(tmp, "contracts/public.provenance.json"), JSON.stringify({
      canonicalUrl: "https://honua.io/schemas/other.json",
      sourceCommit: "a".repeat(40),
      sourcePath: "schemas/public.json",
      sha256: digest,
    }));
    assert.match(checkContractDrift(tmp).errors.join("\n"), /canonicalUrl does not match/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});
