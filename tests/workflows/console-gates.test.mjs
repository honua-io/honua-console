import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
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

test('a live test that needs the nightly server runs in the nightly job and only there', () => {
  const tests = 'tests/Honua.Console.IntegrationTests';
  const marked = readdirSync(resolve(repoRoot, tests), { recursive: true })
    .filter(path => path.endsWith('.cs') && !/^(bin|obj)\//.test(path))
    .flatMap(path => [...read(`${tests}/${path}`).matchAll(/\[Trait\("Server", "(\w+)"\)\]\s+public (?:async )?(?:Task|void) (\w+)\(/g)])
    .map(([, server, name]) => `${server} ${name}`);
  assert.deepEqual(marked.sort(), [
    'Nightly ChangingAReport_ChangesOnlyThatPart',
    'Nightly SavingAReportWithoutAChange_KeepsItsContent',
    'Nightly TheRolesPage_OffersNoCustomRoleAndSaysWhereRolesComeFrom',
  ]);

  const suiteFilter = workflow => read(`.github/workflows/${workflow}`).match(/--filter "(FullyQualifiedName!~ConsoleEndToEndSmokeHarnessTests[^"]*)"/)[1];
  const leftOutServers = workflow => suiteFilter(workflow).split('&').filter(term => term.startsWith('Server'));
  assert.deepEqual(leftOutServers('console-live-integration.yml'), ['Server!=Nightly']);
  assert.deepEqual(leftOutServers('console-nightly.yml'), []);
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
