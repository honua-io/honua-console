using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[Collection(CrossCuttingIntegrationCollection.Name)]
public sealed class VersionContractDriftCrossCuttingTests
{
    private readonly CrossCuttingFixture _fixture;

    public VersionContractDriftCrossCuttingTests(CrossCuttingFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact]
    public async Task PinnedServerContract_IsResolvable_RecordedInEvidence_AndMatchesConsoleProjection()
    {
        Skip.If(_fixture.SkipReason is not null, _fixture.SkipReason ?? string.Empty);

        // --- Independent read: the server-owned version + metadata-contract descriptor. ---
        using var verifier = _fixture.CreateVerifier();
        var contract = await verifier.GetServerContractAsync();

        // The console EXPECTS its pinned contract routes to resolve. A rename/removal of BOTH
        // /api/v1/admin/version AND /api/v1/admin/capabilities is the EXACT drift this fact exists to catch,
        // so it must FAIL (and record evidence) rather than skip — a skip here would let the drift slip
        // through a green nightly run, which is the failure mode Codex flagged.
        if (contract is null)
        {
            await WriteDisappearedEvidenceAsync();
            Assert.Fail(
                "Neither /api/v1/admin/version nor /api/v1/admin/capabilities resolved against the pinned server "
                + "— the console's expected contract routes have drifted (both renamed/removed). Evidence recorded.");
        }

        // At least one of version/capabilities is mounted (asserted via the route flags); a mounted version
        // route must carry a non-empty server version.
        Assert.True(
            contract!.VersionRouteMounted || contract.CapabilitiesRouteMounted,
            "Neither the version nor the capabilities contract route resolved against the pinned server.");
        if (contract.VersionRouteMounted)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(contract.Version),
                "The pinned server's /api/v1/admin/version returned no version string (contract drift).");
        }

        // --- Console read path: the operate client surfaces the same version/contract. ---
        var operateClient = _fixture.CreateOperateClient();
        var consoleVersion = await operateClient.GetVersionAsync();
        var consoleCapabilities = await operateClient.GetCapabilitiesAsync();

        string? consoleProjectedVersion = consoleVersion.Data?.Version ?? consoleCapabilities.Data?.ServerVersion;

        // When the version contract route is mounted on the server, the console read path must resolve a
        // non-empty version that agrees with the independent oracle (rule #2). A broken console route
        // (404/500/empty) must fail rather than passing silently while the oracle succeeds.
        if (contract.VersionRouteMounted)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(consoleVersion.Data?.Version),
                "The console client returned no version string even though /api/v1/admin/version is mounted.");
            Assert.Equal(contract.Version, consoleVersion.Data!.Version);

            if (!string.IsNullOrWhiteSpace(contract.MetadataApiVersion))
            {
                Assert.False(
                    string.IsNullOrWhiteSpace(consoleVersion.Data.MetadataApiVersion),
                    "The console client returned no metadataApiVersion even though the server reported one.");
                Assert.Equal(contract.MetadataApiVersion, consoleVersion.Data.MetadataApiVersion);
            }
        }

        // --- Evidence out: record the pinned contract so drift is visible in the nightly artifacts. ---
        var evidence = new ContractDriftEvidence
        {
            ServerImage = _fixture.Options.ServerImage
                ?? _fixture.Options.ExternalBaseUri?.ToString()
                ?? _fixture.BaseAddress.ToString(),
            ServerBaseAddress = _fixture.BaseAddress.ToString(),
            ServerVersion = contract.Version,
            MetadataApiVersion = contract.MetadataApiVersion,
            MetadataSchemaVersion = contract.MetadataSchemaVersion,
            VersionRouteMounted = contract.VersionRouteMounted,
            CapabilitiesRouteMounted = contract.CapabilitiesRouteMounted,
            ConsoleProjectedVersion = consoleProjectedVersion
        };
        await evidence.WriteAsync();
    }

    // Records the drift (both contract routes absent) in the evidence file so the failure is collected as a
    // nightly artifact alongside the failing assertion, rather than vanishing into a skipped fact.
    private async Task WriteDisappearedEvidenceAsync()
    {
        var evidence = new ContractDriftEvidence
        {
            ServerImage = _fixture.Options.ServerImage
                ?? _fixture.Options.ExternalBaseUri?.ToString()
                ?? _fixture.BaseAddress.ToString(),
            ServerBaseAddress = _fixture.BaseAddress.ToString(),
            ServerVersion = null,
            MetadataApiVersion = null,
            MetadataSchemaVersion = null,
            VersionRouteMounted = false,
            CapabilitiesRouteMounted = false,
            ConsoleProjectedVersion = null
        };
        await evidence.WriteAsync();
    }
}
