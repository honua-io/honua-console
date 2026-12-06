using Honua.Sdk.Admin.Models;

namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminGeoservicesImportProgress
{
    public int FailedFeatures { get; init; }

    public int AttachmentsProcessed { get; init; }

    public int FailedAttachments { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? FidelityVerdict { get; init; }

    public IReadOnlyList<MigrationFidelityDifference> FidelityDifferences { get; init; } = [];
}
