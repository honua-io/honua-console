using System.Text.Json.Nodes;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

// One published layer with every stored setting filled, read back as the server stores it.
internal sealed class SeededLayer
{
    private readonly EditorRoundTripFixture _server;

    private SeededLayer(EditorRoundTripFixture server, string suffix)
    {
        _server = server;
        ServiceName = $"round_trip_{suffix}";
        Table = $"assets_{suffix}";
    }

    public string ServiceName { get; }

    public string Table { get; }

    public string ConnectionId { get; private set; } = string.Empty;

    public int LayerId { get; private set; }

    public const int IndexInService = 0;

    public const int InspectionsIndexInService = 1;

    public string LayerName => $"assets_{Table[^8..]}";

    public string ResourceId => $"res-layer-{ConnectionId}-{LayerId}";

    public string PublicationId => $"pub-svc-publish-{ServiceName}-layer-{ConnectionId}-{LayerId}";

    public string ConsoleId => $"{ConnectionId}-layer-{LayerId}";

    public string LayerPath => $"/api/v1/admin/metadata/layers/{LayerId}";

    public string ServicePath => $"/api/v1/admin/services/{ServiceName}";

    public static async Task<SeededLayer> CreateAsync(EditorRoundTripFixture server)
    {
        var layer = new SeededLayer(server, Guid.NewGuid().ToString("N")[..8]);
        await layer.CreateTablesAsync();
        layer.ConnectionId = await server.UseDatabaseConnectionAsync();
        layer.LayerId = await layer.PublishAsync(layer.Table, layer.LayerName);
        var inspections = await layer.PublishAsync($"{layer.Table}_inspections", "Inspections");
        await layer.FillServiceSettingsAsync();
        await layer.FillLayerSettingsAsync(inspections);
        return layer;
    }

    public static async Task<SeededLayer> CreateEditableAsync(EditorRoundTripFixture server)
    {
        var layer = new SeededLayer(server, Guid.NewGuid().ToString("N")[..8]);
        await layer.CreateTablesAsync();
        layer.ConnectionId = await server.UseDatabaseConnectionAsync();
        layer.LayerId = await layer.PublishAsync(layer.Table, layer.LayerName, "Query", "Create", "Update");
        return layer;
    }

    public async Task<JsonNode> ReadAsync()
    {
        var graph = await _server.ReadStoredMetadataAsync();
        var resources = graph["resources"]!.AsArray();
        var resource = resources.Single(item => (string?)item!["metadata"]!["id"] == ResourceId)!;
        var services = graph["services"]!.AsArray();
        var service = services.First(item => (string?)item!["metadata"]!["name"] == ServiceName)!;
        // The stored document repeats "resources" as "objects" and "publications" as "layers".
        Assert.True(JsonNode.DeepEquals(resources, graph["objects"]));
        Assert.True(JsonNode.DeepEquals(graph["publications"], graph["layers"]));
        graph.Remove("objects");
        graph.Remove("layers");
        resources.Remove(resource);
        services.Remove(service);
        var publications = graph["publications"]!.AsArray();
        JsonNode[] published = [.. publications.Where(item => ((string)item!["metadata"]!["id"]!).Contains(ServiceName, StringComparison.Ordinal))!];
        foreach (var publication in published)
        {
            publications.Remove(publication);
        }

        return new JsonObject
        {
            ["layer"] = resource,
            ["service"] = service,
            ["publications"] = new JsonArray([.. published]),
            ["everythingElse"] = graph
        };
    }

    private Task CreateTablesAsync() => _server.ExecuteSqlAsync($"""
        CREATE EXTENSION IF NOT EXISTS postgis;
        CREATE TABLE public.{Table} (
            id integer PRIMARY KEY, name text NOT NULL, category text, floors integer, height double precision,
            inspected boolean, recorded_at timestamptz, retired_at timestamptz, global_id uuid, created_by text, created_on timestamptz,
            edited_by text, edited_on timestamptz, geom geometry(Point, 3857) NOT NULL);
        INSERT INTO public.{Table} (id, name, category, floors, height, inspected, recorded_at, global_id, geom) VALUES
            (1, 'Alpha', 'school', 2, 10.5, true, '2026-01-02T03:04:05Z', gen_random_uuid(), ST_SetSRID(ST_MakePoint(100, 200), 3857)),
            (2, 'Bravo', 'clinic', 4, 20.5, false, '2026-02-03T04:05:06Z', gen_random_uuid(), ST_SetSRID(ST_MakePoint(110, 210), 3857));
        CREATE TABLE public.{Table}_inspections (
            id integer PRIMARY KEY, asset_id integer, result text, geom geometry(Point, 3857) NOT NULL);
        INSERT INTO public.{Table}_inspections VALUES (1, 1, 'passed', ST_SetSRID(ST_MakePoint(100, 200), 3857));
        """);

    private async Task<int> PublishAsync(string table, string layerName, params string[] capabilities)
    {
        var published = await _server.SendAsync(HttpMethod.Post, $"/api/v1/admin/connections/{ConnectionId}/layers", new JsonObject
        {
            ["schema"] = "public",
            ["table"] = table,
            ["layerName"] = layerName,
            ["serviceName"] = ServiceName,
            ["description"] = "Public buildings",
            ["license"] = "CC-BY-4.0",
            ["attribution"] = "City survey",
            ["publisher"] = "City",
            ["licenseUrl"] = "https://example.org/license",
            ["sourceUrl"] = "https://example.org/source",
            ["geometryColumn"] = "geom",
            ["geometryType"] = "Point",
            ["srid"] = 3857,
            ["primaryKey"] = "id",
            ["enabled"] = true,
            ["capabilities"] = capabilities.Length == 0 ? null : new JsonArray([.. capabilities.Select(name => JsonValue.Create(name))]),
            ["storageMode"] = capabilities.Length == 0 ? null : "managed",
            ["supportsAttachments"] = capabilities.Length > 0
        });
        return (int)published["layerId"]!;
    }

    private async Task FillServiceSettingsAsync()
    {
        await PutAsync($"{ServicePath}/access-policy", """
            {"allowAnonymous":true,"allowAnonymousWrite":false,"allowedRoles":["viewer","auditor"],"allowedWriteRoles":["editor"]}
            """);
    }

    private async Task FillLayerSettingsAsync(int inspectionsLayerId)
    {
        await PutAsync($"{ServicePath}/layers/0/metadata", """
            {"editing":{"globalIdField":"global_id","supportsAttachments":true,"create":false,"update":false,"delete":false,
               "creatorField":"created_by","createdAtField":"created_on","editorField":"edited_by","updatedAtField":"edited_on"},
             "display":{"minScale":100000,"maxScale":500,"defaultVisibility":false,"displayField":"category"},
             "timeInfo":{"startTimeField":"recorded_at","endTimeField":"retired_at","trackIdField":"name"}}
            """);
        await PutAsync($"{LayerPath}/filter", """{"permanentFilter":{"expression":"floors > 0","language":"cql2-text"}}""");
        await PutAsync($"{LayerPath}/fields", """
            {"fields":[
              {"name":"name","alias":"Building name"},
              {"name":"category","alias":"Category","domain":{"type":"codedValue","name":"categories","mergePolicy":"defaultValue","splitPolicy":"duplicate",
                "codedValues":[{"code":"school","name":"School"},{"code":"clinic","name":"Clinic"}]}},
              {"name":"floors","alias":"Floors","domain":{"type":"range","name":"floors","range":[0,60]}},
              {"name":"created_by","hidden":true}]}
            """);
        await PutAsync($"{LayerPath}/popup-info", """
            {"title":"{name}","description":"<b>{category}</b>","showAttachments":true,"expressionInfos":[{"name":"expr0","title":"Age","expression":"1"}],
             "fieldInfos":[{"fieldName":"name","label":"Name","visible":true,"tooltip":"Official name","stringFieldOption":"textbox"},
                           {"fieldName":"height","label":"Height","visible":true,"format":{"places":2,"digitSeparator":true}}]}
            """);
        await PutAsync($"{LayerPath}/drawing-info", DrawingInfo);
        await PutAsync($"{LayerPath}/relationships", new JsonObject
        {
            ["relationships"] = new JsonArray(new JsonObject
            {
                ["id"] = "inspections",
                ["name"] = "Inspections",
                ["description"] = "Yearly inspections",
                ["relatedStorageLayerId"] = inspectionsLayerId,
                ["role"] = "origin",
                ["cardinality"] = "one-to-many",
                ["originField"] = "id",
                ["destinationField"] = "asset_id",
                ["geoServicesRelationshipId"] = 7
            })
        }.ToJsonString());
        await FillDiscoveryMetadataAsync();
    }

    private async Task FillDiscoveryMetadataAsync()
    {
        var schemas = JsonNode.Parse("""
            {"schemas":[
              {"name":"review_year","title":"Review year","description":"Year of the last review","type":"number","appliesTo":["resources"],"facetable":false},
              {"name":"surveyed","title":"Surveyed","type":"date"},
              {"name":"tags","title":"Tags","type":"stringList"},
              {"name":"department","title":"Department","type":"enum","allowedValues":["Planning","Roads"]},
              {"name":"verified","title":"Verified","type":"boolean"}]}
            """)!;
        schemas["etag"] = await EtagAsync("/api/v1/admin/metadata/schemas");
        await PutAsync("/api/v1/admin/metadata/schemas", schemas.ToJsonString());
        var metadata = JsonNode.Parse("""
            {"title":"Public assets","description":"Public buildings","keywords":["buildings","assets"],"license":"CC-BY-4.0","attribution":"City survey",
             "publisher":"City","contactPoint":{"name":"GIS desk","email":"gis@example.org","url":"https://example.org/contact","phone":"+1 555-0100"},
             "fees":"None","accessConstraints":"Internal use",
             "customFields":{"review_year":2026,"surveyed":"2026-05-04","tags":["school","clinic"],"department":"Roads","verified":true}}
            """)!;
        metadata["etag"] = await EtagAsync($"{LayerPath}/discovery");
        await PutAsync($"{LayerPath}/discovery", metadata.ToJsonString());
    }

    private async Task<string> EtagAsync(string path) => (string)(await _server.GetAsync(path))["etag"]!;

    public const string DrawingInfo = """
        {"transparency":20,"scaleSymbols":true,"showLabels":true,
         "renderer":{"type":"uniqueValue","field1":"category","field2":null,"field3":null,"fieldDelimiter":",","rotationType":"geographic",
           "defaultLabel":"Other","defaultSymbol":{"type":"esriSMS","style":"esriSMSCircle","color":[120,120,120,255],"size":6,"angle":15,"xoffset":1,"yoffset":2,"outline":{"color":[0,0,0,255],"width":1}},
           "uniqueValueInfos":[{"value":"school","label":"School","description":"Public schools","symbol":{"type":"esriSMS","style":"esriSMSSquare","color":[200,30,30,255],"size":8,"angle":0,"xoffset":0,"yoffset":0,"outline":{"color":[0,0,0,255],"width":1}}}]},
         "labelingInfo":[{"labelPlacement":"esriServerPointLabelPlacementAboveRight","labelExpression":"[name]","where":"floors > 1","minScale":50000,"maxScale":100,"useCodedValues":true,
           "symbol":{"type":"esriTS","color":[10,20,30,255],"haloSize":1.5,"haloColor":[255,255,255,255],"font":{"family":"Arial","size":11,"style":"italic","weight":"bold","decoration":"none"}}}]}
        """;

    private Task PutAsync(string path, string body) => _server.SendAsync(HttpMethod.Put, path, JsonNode.Parse(body));
}
