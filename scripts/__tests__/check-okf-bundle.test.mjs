import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "../..");

test("OKF bundle manifest aligns timestamp rejection with canonical v0.2 producer policy", () => {
  const manifest = JSON.parse(readFileSync(join(root, "docs/okf-bundle.v1.json"), "utf8"));
  assert.match(manifest.rejectedFields.timestamp, /Legacy OKF v0\.1 field/);
  assert.match(manifest.rejectedFields.timestamp, /does not forbid legacy consumers from accepting v0\.1/);

  const checker = readFileSync(join(root, "scripts/check-okf-bundle.py"), "utf8");
  assert.match(checker, /v0\.1 used `timestamp`/);
  assert.doesNotMatch(checker, /There is no `timestamp` field in the specification/);
});

test("check-okf-bundle passes on repository docs", () => {
  const result = spawnSync("python3", [join(root, "scripts/check-okf-bundle.py")], {
    cwd: root,
    encoding: "utf8",
  });
  assert.equal(result.status, 0, result.stderr + result.stdout);
});
