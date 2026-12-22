import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { mkdtemp, mkdir, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

import { checkContractDrift } from "../check-contract-drift.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const script = join(root, "scripts/check-contract-drift.mjs");

function sha256(text) {
  return createHash("sha256").update(text).digest("hex");
}

test("repository vendored contracts match their provenance manifests", () => {
  const result = checkContractDrift(root);
  assert.equal(result.ok, true, result.errors.join("\n"));
  assert.equal(result.checked, 3);
});

test("drift checker exits non-zero when a vendored contract byte changes", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-drift-"));
  try {
    const contractDir = join(tmp, "contracts/sample");
    await mkdir(contractDir, { recursive: true });
    const content = '{"version":"1.0"}\n';
    const digest = sha256(content);
    await writeFile(join(contractDir, "sample.json"), content);
    await writeFile(join(contractDir, "sample.provenance.json"), JSON.stringify({
      sourceRepository: "honua-io/honua-server",
      sourceCommit: "a".repeat(40),
      sourcePath: "schemas/sample.json",
      sha256: digest,
    }));
    await writeFile(join(tmp, "contracts/provenance.v1.json"), JSON.stringify({
      schema: "honua.contract-provenance-index.v1",
      contracts: [{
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
      }],
    }));

    const clean = checkContractDrift(tmp, { checkStaleness: true, asOfDate: "2026-12-20" });
    assert.equal(clean.ok, true, clean.errors.join("\n"));

    const stale = spawnSync(process.execPath, [
      script, "--repo-root", tmp, "--check-staleness", "--as-of", "2027-02-01",
    ], { encoding: "utf8" });
    assert.notEqual(stale.status, 0);
    assert.match(stale.stdout, /stale/i);

    await writeFile(join(contractDir, "sample.json"), '{"version":"1.1"}\n');
    const drifted = spawnSync(process.execPath, [script, "--repo-root", tmp], { encoding: "utf8" });
    assert.notEqual(drifted.status, 0);
    assert.match(drifted.stdout, /SHA-256 drift/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});

test("drift checker fails closed when a vendored file or manifest is missing", async () => {
  const tmp = await mkdtemp(join(tmpdir(), "console-contract-missing-"));
  try {
    const missingManifest = checkContractDrift(tmp);
    assert.equal(missingManifest.ok, false);

    await mkdir(join(tmp, "contracts"), { recursive: true });
    await writeFile(join(tmp, "contracts/provenance.v1.json"), JSON.stringify({
      schema: "honua.contract-provenance-index.v1",
      contracts: [{
        id: "gone",
        sourceRepository: "honua-io/honua-server",
        sourceCommit: "b".repeat(40),
        sourcePath: "schemas/gone.json",
        localPath: "contracts/gone.json",
        sha256: "c".repeat(64),
        bytes: 10,
      }],
    }));
    const missingFile = checkContractDrift(tmp);
    assert.equal(missingFile.ok, false);
    assert.match(missingFile.errors.join("\n"), /missing vendored contract file/i);

    await writeFile(join(tmp, "contracts/provenance.v1.json"), JSON.stringify({
      schema: "honua.contract-provenance-index.v1",
      contracts: [{
        id: "escape",
        sourceRepository: "honua-io/honua-server",
        sourceCommit: "b".repeat(40),
        sourcePath: "schemas/escape.json",
        localPath: "../../etc/passwd",
        sha256: "c".repeat(64),
        bytes: 10,
      }],
    }));
    const traversal = checkContractDrift(tmp);
    assert.equal(traversal.ok, false);
    assert.match(traversal.errors.join("\n"), /unsafe or invalid localPath/i);

    const schemaContent = '{"schema":"ok"}\n';
    const schemaDigest = sha256(schemaContent);
    await writeFile(join(tmp, "contracts/public.json"), schemaContent);
    await writeFile(join(tmp, "contracts/public.provenance.json"), JSON.stringify({
      canonicalUrl: "https://honua.io/schemas/public.json",
      sourceCommit: "a".repeat(40),
      sourcePath: "schemas/public.json",
      sha256: schemaDigest,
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
        sha256: schemaDigest,
        bytes: Buffer.byteLength(schemaContent),
      }],
    }));
    assert.equal(checkContractDrift(tmp).ok, true);

    await writeFile(join(tmp, "contracts/public.provenance.json"), JSON.stringify({
      canonicalUrl: "https://honua.io/schemas/other.json",
      sourceCommit: "a".repeat(40),
      sourcePath: "schemas/public.json",
      sha256: schemaDigest,
    }));
    assert.match(checkContractDrift(tmp).errors.join("\n"), /canonicalUrl does not match/);
  } finally {
    await rm(tmp, { recursive: true, force: true });
  }
});
