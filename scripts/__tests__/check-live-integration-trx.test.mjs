import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const repoRoot = resolve(fileURLToPath(new URL('../..', import.meta.url)));
const checkerPath = resolve(repoRoot, 'scripts/check-live-integration-trx.py');

const REQUIRED_INTEGRATION_TESTS = [
  'PaidServer_ActualLicenseStatusRendersExpiryWarning',
  'Catalog_SeedsContentAndRendersFromLiveServer',
  'ConsoleE2eChain_DrivesCatalogStudioAndOperate_AgainstLiveServer',
  'PublicPublish_LandsAtRouteWithVisibility_AndIsAnonymouslyReachable',
  'PrivatePublish_LandsButIsNotAnonymouslyReachable',
  'InvalidPublish_IsRejected_AndNothingLands',
  'LayerPublish_ReadBackEqualsConfig_AndReapplyIsStable',
  'UnauthorizedLayerPublish_IsBlocked_AndNothingLands',
  'UnauthorizedContentPublish_IsBlocked_AndNoRouteLands',
  'PinnedServerContract_IsResolvable_RecordedInEvidence_AndMatchesConsoleProjection',
  'PublishingWorkspace_SeedsPublicationAndRendersFromLiveServer',
  'SetLayerEnabled_DisableThenEnable_ReflectsInRegistryAndQueryability',
  'UpdateProtocols_RestrictToFeatureServer_ReflectsInSettingsAndProtocolSurface',
  'UpdateProtocols_WithInvalidProtocol_IsRejectedAndNothingChanges',
  'UpdateProtocols_ReapplyIdenticalConfig_IsIdempotent',
  'UpdateAccessPolicy_ChangeAnonymousAccess_ReflectsInSettings',
  'CreateListAndRevokeRoundTripAgainstTheLiveServer',
  'ExplicitSourceAndOptionalTargetControlTheStoredGeometry(target: 4326, expectedStored: 4326)',
  'ExplicitSourceAndOptionalTargetControlTheStoredGeometry(target: null, expectedStored: 2193)',
  'CatalogAndRootRenderFromTheLiveServerAndAnonymousWritesAreRefused',
  'ServiceLayerPublish_LandsQueryableLayer_AndConsoleRendersIt',
  'ServiceLayerPublish_WithInvalidConfig_IsRejectedAndNothingLands',
  'ServiceLayerPublish_RoundTrip_ReadBackEqualsConfiguredState',
  'ShareAccess_SeedsItemAndDrivesShareLifecycleFromLiveServer',
  'MintedPublicLink_GrantsAnonymousAccess_WhileUnmintedAndRevokedTokensDoNot',
  'MintedEmbedToken_GrantsAnonymousEmbedRedemption',
  'PrivateItem_IsNotAnonymouslyResolvable',
  'FormBuilder_SeedsDraftAndRendersFromLiveServer',
  'ReportBuilder_PublishesRepublishesRollsBackAndRendersFromLiveServer',
  'WorkflowEditor_RendersNodeRegistryAndCreatedPackage_FromLiveServer',
  'WorkflowEditor_DryRunAndPublish_BindToLiveServer',
  'CatalogDiscovery_RouteMountedDiscriminator_And_ConsoleReflectsServerRegistry',
  'TemporalViewer_RendersTemporalHistory_FromLiveServer',
  'TemporalCapability_ForPublishedLayer_ConsoleReflectionMatchesServerCapability',
  'TemporalCapability_ForUnconfiguredSource_ConsoleReportsCapabilityState_NeverFabricates',
  ...casesOf('SavingWithoutAChange_KeepsTheWholeDocument', 20),
  ...casesOf('ChangingOneControl_ChangesOnlyThatPath', 20),
  'AnInvalidCustomFieldEntry_IsRefusedAndTheStoredValueStays',
  'RepublishingAReport_WhenItsContentCannotBeRead_IsRefused',
  'AForm_OffersTheFieldsOfTheLayerItNames',
  'CreatedFieldMask_IsStoredAsItWasFilledIn',
  'CreatedExport_NamesTheLayerThatWasChosen',
  ...casesOf('PublishedForm_GivesTheExpectedVerdict', 8),
  ...casesOf('PublishWizard_AsksBeforeItChangesTheServer', 2),
];

const NIGHTLY_SERVER_TESTS = [
  'SavingAReportWithoutAChange_KeepsItsContent',
  'ChangingAReport_ChangesOnlyThatPart',
  'TheRolesPage_OffersNoCustomRoleAndSaysWhereRolesComeFrom',
];

function casesOf(method, count) {
  return Array.from({ length: count }, (_, index) => `${method}(case: ${index})`);
}

function makeTrx(entries) {
  const results = entries
    .map(
      ({ name, outcome }) =>
        `<UnitTestResult testName="Honua.Console.Tests.Suite.${name}" outcome="${outcome}" />`,
    )
    .join('\n');
  return `<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
${results}
  </Results>
</TestRun>`;
}

function withTempDir(run) {
  const dir = mkdtempSync(join(tmpdir(), 'honua-trx-check-'));
  try {
    return run(dir);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

function runChecker(args) {
  return spawnSync('python3', [checkerPath, ...args], { encoding: 'utf8' });
}

test('integration checker passes when all required proofs pass and only known skips are NotExecuted', () => {
  withTempDir(dir => {
    const entries = [
      ...REQUIRED_INTEGRATION_TESTS.map(name => ({ name, outcome: 'Passed' })),
      { name: 'NamedReplica_LandsServerSide_AndConsoleReplicaListReflectsIt', outcome: 'NotExecuted' },
      { name: 'TemporalViewer_RendersReplicaConflictReview_FromLiveServer', outcome: 'NotExecuted' },
      { name: 'LayerPublish_WithInvalidConfig_ReturnsFieldErrors_AndNothingLands', outcome: 'NotExecuted' },
    ];
    writeFileSync(join(dir, 'integration.trx'), makeTrx(entries));

    const result = runChecker([dir]);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.stdout, /Verified 90 live-integration proof\(s\) across 43 test\(s\)/);
  });
});

function checkIntegration(options, passed, skipped = []) {
  return withTempDir(dir => {
    writeFileSync(join(dir, 'integration.trx'), makeTrx([
      ...[...REQUIRED_INTEGRATION_TESTS, ...passed].map(name => ({ name, outcome: 'Passed' })),
      ...skipped.map(name => ({ name, outcome: 'NotExecuted' })),
    ]));
    return runChecker([...options, dir]);
  });
}

const refusesTheSkipOf = name => new RegExp(`Unexpected test outcome 'NotExecuted' for .*${name}`);

test('the nightly job requires every test that only its server can run', () => {
  assert.equal(checkIntegration(['--nightly'], NIGHTLY_SERVER_TESTS).status, 0);
  for (const name of NIGHTLY_SERVER_TESTS) {
    const others = NIGHTLY_SERVER_TESTS.filter(candidate => candidate !== name);
    assert.match(checkIntegration(['--nightly'], others).stderr, new RegExp(`Expected 1 ${name} proof\\(s\\), found 0`));
    assert.match(checkIntegration(['--nightly'], others, [name]).stderr, refusesTheSkipOf(name));
  }
});

test('the pull request job refuses a skipped test that belongs to the nightly server', () => {
  for (const name of NIGHTLY_SERVER_TESTS) {
    assert.match(checkIntegration([], [], [name]).stderr, refusesTheSkipOf(name));
  }
});

test('integration checker fails closed on missing dir, empty TRX, malformed XML, and unexpected skip', () => {
  withTempDir(dir => {
    assert.notEqual(runChecker([join(dir, 'missing')]).status, 0);

    writeFileSync(join(dir, 'integration.trx'), makeTrx([]));
    assert.notEqual(runChecker([dir]).status, 0);

    writeFileSync(join(dir, 'integration.trx'), '<TestRun><broken');
    assert.notEqual(runChecker([dir]).status, 0);

    const withUnexpectedSkip = [
      ...REQUIRED_INTEGRATION_TESTS.map(name => ({ name, outcome: 'Passed' })),
      { name: 'SomeUnrelatedLiveTest_Skipped', outcome: 'NotExecuted' },
    ];
    writeFileSync(join(dir, 'integration.trx'), makeTrx(withUnexpectedSkip));
    const skipResult = runChecker([dir]);
    assert.notEqual(skipResult.status, 0);
    assert.match(skipResult.stderr, /SomeUnrelatedLiveTest_Skipped/);
  });
});

test('integration checker fails closed on unrelated Failed outcome and skipped required proof', () => {
  withTempDir(dir => {
    const withUnrelatedFailure = [
      ...REQUIRED_INTEGRATION_TESTS.map(name => ({ name, outcome: 'Passed' })),
      { name: 'UnrelatedIntegrationTest', outcome: 'Failed' },
    ];
    writeFileSync(join(dir, 'integration.trx'), makeTrx(withUnrelatedFailure));
    assert.notEqual(runChecker([dir]).status, 0);

    const withSkippedRequired = REQUIRED_INTEGRATION_TESTS.map((name, index) => ({
      name,
      outcome: index === 0 ? 'NotExecuted' : 'Passed',
    }));
    writeFileSync(join(dir, 'integration.trx'), makeTrx(withSkippedRequired));
    assert.notEqual(runChecker([dir]).status, 0);
  });
});

test('shell checker passes with source-build skips only when not required and fails on Docker/other skips', () => {
  withTempDir(dir => {
    const entries = [
      { name: 'OperatePageRendersLiveHonuaServerDataFromTestcontainers', outcome: 'Passed' },
      { name: 'GitOpsReleaseDetailBindsToLiveReleasePackageEndpoint', outcome: 'NotExecuted' },
      { name: 'OperateConnectionsSurfaceRendersFromLiveHonuaServerData', outcome: 'NotExecuted' },
    ];
    writeFileSync(join(dir, 'shell.trx'), makeTrx(entries));

    const optional = runChecker(['--shell', dir]);
    assert.equal(optional.status, 0, optional.stderr);
    assert.match(optional.stdout, /Verified 1 shell proof\(s\) across 1 test\(s\)/);

    const required = runChecker(['--shell', '--require-source-build', dir]);
    assert.notEqual(required.status, 0);
    assert.match(required.stderr, /NotExecuted/);

    writeFileSync(
      join(dir, 'shell.trx'),
      makeTrx([{ name: 'OperatePageRendersLiveHonuaServerDataFromTestcontainers', outcome: 'NotExecuted' }]),
    );
    assert.notEqual(runChecker(['--shell', dir]).status, 0);

    writeFileSync(
      join(dir, 'shell.trx'),
      makeTrx([
        { name: 'OperatePageRendersLiveHonuaServerDataFromTestcontainers', outcome: 'Passed' },
        { name: 'UnexpectedShellSkip', outcome: 'NotExecuted' },
      ]),
    );
    assert.notEqual(runChecker(['--shell', dir]).status, 0);

    writeFileSync(join(dir, 'shell.trx'), makeTrx([]));
    assert.notEqual(runChecker(['--shell', dir]).status, 0);

    writeFileSync(join(dir, 'shell.trx'), '<broken');
    assert.notEqual(runChecker(['--shell', dir]).status, 0);
  });
});

test('checker rejects --require-source-build without --shell', () => {
  assert.notEqual(runChecker(['--require-source-build']).status, 0);
});
