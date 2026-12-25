#!/usr/bin/env python3
"""Verify that required live-integration or Shell Testcontainers TRX proofs ran and passed."""
from __future__ import annotations

import argparse
import pathlib
import sys
import xml.etree.ElementTree as ET

# Covers all 13 Testcontainers fixtures plus LicenseExpiryBannerIntegrationTests.
REQUIRED_COUNTS: dict[str, int] = {
    "PaidServer_ActualLicenseStatusRendersExpiryWarning": 1,
    "Catalog_SeedsContentAndRendersFromLiveServer": 1,
    "ConsoleE2eChain_DrivesCatalogStudioAndOperate_AgainstLiveServer": 1,
    "PublicPublish_LandsAtRouteWithVisibility_AndIsAnonymouslyReachable": 1,
    "PrivatePublish_LandsButIsNotAnonymouslyReachable": 1,
    "InvalidPublish_IsRejected_AndNothingLands": 1,
    "LayerPublish_ReadBackEqualsConfig_AndReapplyIsStable": 1,
    "UnauthorizedLayerPublish_IsBlocked_AndNothingLands": 1,
    "UnauthorizedContentPublish_IsBlocked_AndNoRouteLands": 1,
    "PinnedServerContract_IsResolvable_RecordedInEvidence_AndMatchesConsoleProjection": 1,
    "PublishingWorkspace_SeedsPublicationAndRendersFromLiveServer": 1,
    "SetLayerEnabled_DisableThenEnable_ReflectsInRegistryAndQueryability": 1,
    "UpdateProtocols_RestrictToFeatureServer_ReflectsInSettingsAndProtocolSurface": 1,
    "UpdateProtocols_WithInvalidProtocol_IsRejectedAndNothingChanges": 1,
    "UpdateProtocols_ReapplyIdenticalConfig_IsIdempotent": 1,
    "UpdateAccessPolicy_ChangeAnonymousAccess_ReflectsInSettings": 1,
    "CreateListAndRevokeRoundTripAgainstTheLiveServer": 1,
    "ExplicitSourceAndOptionalTargetControlTheStoredGeometry": 2,
    "CatalogAndRootRenderFromTheLiveServerAndAnonymousWritesAreRefused": 1,
    "ServiceLayerPublish_LandsQueryableLayer_AndConsoleRendersIt": 1,
    "ServiceLayerPublish_WithInvalidConfig_IsRejectedAndNothingLands": 1,
    "ServiceLayerPublish_RoundTrip_ReadBackEqualsConfiguredState": 1,
    "ShareAccess_SeedsItemAndDrivesShareLifecycleFromLiveServer": 1,
    "MintedPublicLink_GrantsAnonymousAccess_WhileUnmintedAndRevokedTokensDoNot": 1,
    "MintedEmbedToken_GrantsAnonymousEmbedRedemption": 1,
    "PrivateItem_IsNotAnonymouslyResolvable": 1,
    "FormBuilder_SeedsDraftAndRendersFromLiveServer": 1,
    "ReportBuilder_PublishesRepublishesRollsBackAndRendersFromLiveServer": 1,
    "WorkflowEditor_RendersNodeRegistryAndCreatedPackage_FromLiveServer": 1,
    "WorkflowEditor_DryRunAndPublish_BindToLiveServer": 1,
    "CatalogDiscovery_RouteMountedDiscriminator_And_ConsoleReflectsServerRegistry": 1,
    "TemporalViewer_RendersTemporalHistory_FromLiveServer": 1,
    "TemporalCapability_ForPublishedLayer_ConsoleReflectionMatchesServerCapability": 1,
    "TemporalCapability_ForUnconfiguredSource_ConsoleReportsCapabilityState_NeverFabricates": 1,
    "SavingWithoutAChange_KeepsTheWholeDocument": 20,
    "ChangingOneControl_ChangesOnlyThatPath": 20,
    "AnInvalidCustomFieldEntry_IsRefusedAndTheStoredValueStays": 1,
    "RepublishingAReport_WhenItsContentCannotBeRead_IsRefused": 1,
    "AForm_OffersTheFieldsOfTheLayerItNames": 1,
    "CreatedFieldMask_IsStoredAsItWasFilledIn": 1,
    "CreatedExport_NamesTheLayerThatWasChosen": 1,
    "PublishedForm_GivesTheExpectedVerdict": 8,
    "PublishWizard_AsksBeforeItChangesTheServer": 2,
}

# Replica tests lack GeoServices createReplica / offline-sync entitlement on the pinned image.
# FieldErrors validation test is skipped while the pinned image returns empty FieldErrors on invalid publish.
KNOWN_INTEGRATION_SKIPS: frozenset[str] = frozenset({
    "NamedReplica_LandsServerSide_AndConsoleReplicaListReflectsIt",
    "TemporalViewer_RendersReplicaConflictReview_FromLiveServer",
    "LayerPublish_WithInvalidConfig_ReturnsFieldErrors_AndNothingLands",
})

# Only the nightly server returns the stored content of a published report, and only the pinned one stores custom roles.
PINNED_SERVER_COUNTS: dict[str, int] = {
    "CreatedRole_IsStoredAsItWasFilledIn": 1,
}
NIGHTLY_SERVER_COUNTS: dict[str, int] = {
    "SavingAReportWithoutAChange_KeepsItsContent": 1,
    "ChangingAReport_ChangesOnlyThatPart": 1,
}

SHELL_REQUIRED_COUNTS: dict[str, int] = {
    "OperatePageRendersLiveHonuaServerDataFromTestcontainers": 1,
}

SHELL_SOURCE_BUILD_COUNTS: dict[str, int] = {
    "GitOpsReleaseDetailBindsToLiveReleasePackageEndpoint": 1,
    "OperateConnectionsSurfaceRendersFromLiveHonuaServerData": 1,
}


def extract_method_name(test_name: str) -> str:
    return test_name.split("(", 1)[0].rsplit(".", 1)[-1]


def load_trx_results(results_dir: pathlib.Path) -> list[ET.Element]:
    paths = sorted(results_dir.glob("*.trx"))
    if not paths:
        raise AssertionError(f"No TRX files found under {results_dir}")

    results = [
        node
        for path in paths
        for node in ET.parse(path).getroot().iter()
        if node.tag.rsplit("}", 1)[-1] == "UnitTestResult"
    ]
    if not results:
        raise AssertionError(f"No UnitTestResult entries found in TRX files under {results_dir}")
    return results


def check_outcomes(results: list[ET.Element], allowed_skips: frozenset[str]) -> None:
    for node in results:
        outcome = node.get("outcome")
        test_name = node.get("testName", "")
        method = extract_method_name(test_name)
        if outcome == "Passed":
            continue
        if outcome == "NotExecuted" and method in allowed_skips:
            continue
        raise AssertionError(
            f"Unexpected test outcome '{outcome}' for {test_name}: {ET.tostring(node, encoding='unicode')}"
        )


def verify_required_counts(results: list[ET.Element], required_counts: dict[str, int]) -> int:
    for name, expected_count in required_counts.items():
        matched = [node for node in results if extract_method_name(node.get("testName", "")) == name]
        if len(matched) != expected_count:
            raise AssertionError(
                f"Expected {expected_count} {name} proof(s), found {len(matched)}"
            )
        for node in matched:
            if node.get("outcome") != "Passed":
                raise AssertionError(
                    f"Proof {name} did not pass: {ET.tostring(node, encoding='unicode')}"
                )
    return sum(required_counts.values())


def verify_trx_dir(
    results_dir: pathlib.Path,
    required_counts: dict[str, int] = REQUIRED_COUNTS,
    allowed_skips: frozenset[str] = KNOWN_INTEGRATION_SKIPS,
) -> int:
    results = load_trx_results(results_dir)
    check_outcomes(results, allowed_skips)
    return verify_required_counts(results, required_counts)


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Verify live-integration or Shell TRX proofs.")
    parser.add_argument("results_dir", nargs="?", default="artifacts/test-results/integration")
    parser.add_argument("--shell", action="store_true", help="Validate Shell Testcontainers TRX output.")
    parser.add_argument(
        "--require-source-build",
        action="store_true",
        help="With --shell, require source-build live tests to pass with zero skips.",
    )
    parser.add_argument("--nightly", action="store_true", help="The tests ran against the nightly server image.")
    args = parser.parse_args(argv)
    if args.require_source_build and not args.shell:
        parser.error("--require-source-build requires --shell")
    return args


def main(argv: list[str]) -> int:
    args = parse_args(argv[1:])
    results_dir = pathlib.Path(args.results_dir)
    if args.shell:
        required = dict(SHELL_REQUIRED_COUNTS)
        if args.require_source_build:
            required.update(SHELL_SOURCE_BUILD_COUNTS)
            allowed_skips: frozenset[str] = frozenset()
        else:
            allowed_skips = frozenset(SHELL_SOURCE_BUILD_COUNTS)
        label = "shell"
    else:
        this_server, other_server = PINNED_SERVER_COUNTS, NIGHTLY_SERVER_COUNTS
        if args.nightly:
            this_server, other_server = other_server, this_server
        required = REQUIRED_COUNTS | this_server
        allowed_skips = KNOWN_INTEGRATION_SKIPS | other_server.keys()
        label = "live-integration"

    total = verify_trx_dir(results_dir, required, allowed_skips)
    print(f"Verified {total} {label} proof(s) across {len(required)} test(s) in {results_dir}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
