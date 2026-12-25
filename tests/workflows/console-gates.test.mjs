import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const repoRoot = resolve(fileURLToPath(new URL('../..', import.meta.url)));
const read = path => readFileSync(resolve(repoRoot, path), 'utf8');

test('console-nightly validates both shell and integration TRX artifacts', () => {
  const workflow = read('.github/workflows/console-nightly.yml');
  assert.match(workflow, /check-live-integration-trx\.py --shell --require-source-build artifacts\/test-results\/shell/);
  assert.match(workflow, /check-live-integration-trx\.py --shell artifacts\/test-results\/shell/);
  assert.match(workflow, /check-live-integration-trx\.py --nightly artifacts\/test-results\/integration/);
});

test('Shell live-server and Testcontainers tests do not skip on Docker failures after opt-in', () => {
  const gitOps = read('tests/Honua.Console.Shell.Tests/GitOpsReleaseLiveServerTests.cs');
  const operate = read('tests/Honua.Console.Shell.Tests/OperateObservabilityTestcontainersTests.cs');
  assert.doesNotMatch(gitOps, /LooksLikeDockerUnavailable|Docker is unavailable for Testcontainers/);
  assert.doesNotMatch(operate, /IsDockerUnavailable|Docker is unavailable for Testcontainers/);
});

test('broken pull_request_target startup_failure triggers are removed safely', () => {
  assert.equal(existsSync(resolve(repoRoot, '.github/workflows/close-external-prs.yml')), false);

  const runnerLint = read('.github/workflows/runner-label-lint.yml');
  assert.doesNotMatch(runnerLint, /^\s*pull_request_target:/m);
  assert.doesNotMatch(runnerLint, /^\s*pull_request:/m);
  assert.match(runnerLint, /^\s*push:\n\s*branches:\s*\[trunk\]/m);
});
