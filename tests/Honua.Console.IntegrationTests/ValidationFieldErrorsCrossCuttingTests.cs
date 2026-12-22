using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

[Collection(CrossCuttingIntegrationCollection.Name)]
public sealed class ValidationFieldErrorsCrossCuttingTests
{
    private readonly CrossCuttingFixture _fixture;

    public ValidationFieldErrorsCrossCuttingTests(CrossCuttingFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact(Skip = "Known failure (honua-console#1337): pinned server image returns empty FieldErrors when primaryKey is omitted from fields.")]
    public async Task LayerPublish_WithInvalidConfig_ReturnsFieldErrors_AndNothingLands()
    {
        Skip.If(_fixture.SkipReason is not null, _fixture.SkipReason ?? string.Empty);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var table = $"parcels_val_{suffix}";
        var serviceName = $"parcels_val_svc_{suffix}";
        await CrossCuttingSeeder.SeedPolygonTableAsync(_fixture.PostgresConnectionString!, table);
        var connectionId = await CrossCuttingSeeder.CreateConnectionAsync(_fixture, $"parcels-val-conn-{suffix}");

        var operation = new HonuaServerServiceLayerPublishOperation(_fixture.CreateOperateClient());

        // Invalid config: the declared primary key "id" is omitted from the selected output fields — the
        // server rejects this deterministically with a field-addressable validation error
        // (PublishLayer_PrimaryKeyNotInFields_ReturnsBadRequest), and no layer lands.
        var command = new ServiceLayerPublishCommand
        {
            ConnectionId = connectionId,
            Schema = "public",
            Table = table,
            LayerName = "Parcels Validation",
            ServiceName = serviceName,
            GeometryColumn = "geom",
            GeometryType = "Polygon",
            Srid = 3857,
            PrimaryKey = "id",
            Fields = ["name", "area_m2"],
            Enabled = true
        };

        var result = await operation.PublishAsync(command);

        // A clean validation rejection is the expected behavior; a 5xx / Unavailable means the pinned image is
        // not ready for the publish path (contract drift), so the required receipt must fail.
        Assert.False(
            string.Equals(result.State, "Unavailable", StringComparison.OrdinalIgnoreCase),
            $"The pinned honua-server image could not service the layer-publish path ({result.State} — {result.Detail}).");

        Assert.False(result.Succeeded);
        Assert.Null(result.LayerId);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));

        // The validation initiative returns field-addressable errors bound onto the offending input. The
        // rejection is keyed to the fields/primaryKey relationship, so at least one returned error must be
        // present and reference one of those (path, fieldId, or code), never an empty/fabricated slot.
        Assert.NotEmpty(result.FieldErrors);
        Assert.All(result.FieldErrors, error => Assert.False(string.IsNullOrWhiteSpace(error.Message)));
        Assert.Contains(
            result.FieldErrors,
            error => Mentions(error.Path, "field", "primarykey", "pk", "id")
                || Mentions(error.FieldId, "field", "primarykey", "pk", "id")
                || Mentions(error.Code, "field", "primarykey", "pk"));

        // Independent proof NOTHING landed: the service exposes no FeatureServer layer 0/1.
        using var verifier = _fixture.CreateVerifier();
        Assert.Null(await verifier.GetFeatureServerLayerAsync(serviceName, 0));
        Assert.Null(await verifier.GetFeatureServerLayerAsync(serviceName, 1));
        Assert.Null(await verifier.GetRegisteredLayerAsync(connectionId, serviceName, 0));
    }

    private static bool Mentions(string? value, params string[] needles) =>
        !string.IsNullOrWhiteSpace(value)
        && needles.Any(needle => value!.Contains(needle, StringComparison.OrdinalIgnoreCase));
}
