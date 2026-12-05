using System.Net;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerFieldsServerOperationTests
{
    private const int LayerId = 42;

    private const string StatusAndAreaFieldsJson = """
        {
          "success": true,
          "data": {
            "layerId": 42,
            "fields": [
              {
                "name": "status",
                "type": "esriFieldTypeString",
                "alias": "Status",
                "hidden": false,
                "domain": { "name": "status_codes", "type": "codedValue", "codedValues": [{ "code": "A", "name": "Active" }] }
              },
              {
                "name": "area_sqm",
                "type": "esriFieldTypeDouble",
                "alias": "Area",
                "hidden": false
              }
            ]
          }
        }
        """;

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task ServerOperation_SyncSchema_GracefullyHandlesUnsupportedStatusCodes(HttpStatusCode status)
    {
        var handler = ScriptedHttpHandler.Returning(status);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp);

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.False(result.Succeeded);
        Assert.True(result.Unsupported);
        Assert.Equal("Unsupported", result.State);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/v1/admin/metadata/layers/42/sync-schema", request.Uri!.AbsolutePath);
    }

    [Fact]
    public async Task ServerOperation_SyncSchema_ParsesApiResponseEnvelope()
    {
        const string payload = """
            {
              "success": true,
              "data": {
                "storageLayerId": 42,
                "layerId": 42,
                "addedFields": ["owner_name", "zoning_code"],
                "removedFields": ["legacy_col"],
                "updatedFields": [],
                "fields": [
                  { "name": "status", "type": "esriFieldTypeString", "alias": "Status", "hidden": false, "removed": false },
                  { "name": "owner_name", "type": "esriFieldTypeString", "alias": null, "hidden": false, "removed": false },
                  { "name": "zoning_code", "type": "esriFieldTypeString", "alias": null, "hidden": false, "removed": false },
                  { "name": "legacy_col", "type": "esriFieldTypeString", "alias": null, "hidden": true, "removed": true }
                ]
              }
            }
            """;
        var handler = ScriptedHttpHandler.Returning(HttpStatusCode.OK, payload);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp, adminApiKey: "test-key");

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.True(result.Succeeded);
        Assert.False(result.Unsupported);
        Assert.Equal("Synced", result.State);
        Assert.Equal<string>(["owner_name", "zoning_code"], result.AddedFields);
        Assert.Equal<string>(["legacy_col"], result.RemovedFields);
        Assert.Equal(4, result.TotalFieldCount);
        Assert.Contains("2 added", result.Detail, StringComparison.Ordinal);
        Assert.Contains("1 removed", result.Detail, StringComparison.Ordinal);
        Assert.Equal("test-key", Assert.Single(handler.Requests).ApiKey);
    }

    [Fact]
    public async Task ServerOperation_SyncSchema_SurfacesConflictProblemDetails()
    {
        const string problem = """{"title":"Not a PostGIS table","detail":"Layer 42 is not backed by an introspectable PostGIS table."}""";
        var handler = ScriptedHttpHandler.Returning(HttpStatusCode.Conflict, problem);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp);

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.False(result.Succeeded);
        Assert.False(result.Unsupported);
        Assert.Equal("Conflict", result.State);
        Assert.Contains("introspectable PostGIS table", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerOperation_BatchSetFieldsConfiguration_SendsSinglePutPreservingDomains()
    {
        string? capturedPutBody = null;
        var handler = new DelegateHttpHandler(async (req, _) =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return ScriptedHttpHandler.Response(HttpStatusCode.OK, StatusAndAreaFieldsJson);
            }

            capturedPutBody = await req.Content!.ReadAsStringAsync();
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, """{"success":true,"data":{"layerId":42,"fields":[]}}""");
        });

        var baseUri = new Uri("https://honua.example/");
        using var http = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(http, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient);

        var result = await operation.SetFieldsConfigurationAsync(
            LayerId,
            [
                new ConsoleFieldConfigurationChange { FieldName = "status", Alias = "Parcel Status", Hidden = true },
                new ConsoleFieldConfigurationChange { FieldName = "area_sqm", Alias = "Area (m²)", Hidden = false },
            ]);

        Assert.True(result.Succeeded);
        Assert.Equal(2, handler.CallCount);
        AssertStatusAndAreaPut(capturedPutBody!);
    }

    private static void AssertStatusAndAreaPut(string putBody)
    {
        using var doc = JsonDocument.Parse(putBody);
        var fields = doc.RootElement.GetProperty("fields");
        Assert.Equal(2, fields.GetArrayLength());
        Assert.Equal("status", fields[0].GetProperty("name").GetString());
        Assert.Equal("Parcel Status", fields[0].GetProperty("alias").GetString());
        Assert.True(fields[0].GetProperty("hidden").GetBoolean());
        Assert.Equal("status_codes", fields[0].GetProperty("domain").GetProperty("name").GetString());
        Assert.Equal("area_sqm", fields[1].GetProperty("name").GetString());
        Assert.Equal("Area (m²)", fields[1].GetProperty("alias").GetString());
        Assert.False(fields[1].GetProperty("hidden").GetBoolean());
    }
}
