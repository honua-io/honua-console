using System.Net;
using System.Net.Http.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class FileImportCoordinateSystemTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewRequiresTheServerCoordinateSystemContract(bool hasCoordinateSystem)
    {
        using var handler = new ImportHandler { HasCoordinateSystem = hasCoordinateSystem };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var operation = new HonuaServerConsoleFileImportOperation(client, new Authority());
        var result = await operation.PreviewAsync([1, 2, 3], "projected.gpkg");
        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("/prefix/api/v1/admin/import/preview", handler.Path);
        Assert.Equal("operator-environment", handler.Binding);
        Assert.Equal("operator-environment", result.AuthorityBinding);
        if (hasCoordinateSystem)
        {
            Assert.Equal("Checked", result.State);
            Assert.Equal(2193, result.CoordinateSystem!.DetectedSrid);
            Assert.Equal("NZGD2000 / New Zealand Transverse Mercator 2000", result.CoordinateSystem.DetectedCrs!.Name);
        }
        else
        {
            Assert.Equal("Unchecked", result.State);
            Assert.Null(result.CoordinateSystem);
        }
    }

    [Fact]
    public async Task ImportWithoutAReportedSystemAcceptsTheServerOutcome()
    {
        using var handler = new ImportHandler { OmitStoredCoordinates = true };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var operation = new HonuaServerConsoleFileImportOperation(client, new Authority());
        var result = await operation.ImportAsync(Command(null, null) with { ExpectedSourceSrid = null });
        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("Imported", result.State);
        Assert.False(handler.Fields.ContainsKey("SourceSrid"));
        Assert.False(handler.Fields.ContainsKey("TargetSrid"));
        Assert.Null(result.StoredSrid);
        Assert.Null(result.Reprojected);
    }

    [Fact]
    public async Task StructuredImportFailurePreservesTheReasonAndFeatureLocation()
    {
        using var handler = new ImportHandler
        {
            RawResponse = """
                {"success":false,"errorMessage":"GeoJSON feature is missing geometry.",
                 "errorCode":"import.geometry_missing","validationErrors":[
                 {"code":"import.geometry_missing","message":"GeoJSON feature is missing geometry.","featureIndex":2,"field":"geometry"}]}
                """
        };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));

        Assert.False(result.Succeeded);
        Assert.Equal("Rejected", result.State);
        Assert.Equal("GeoJSON feature is missing geometry.", result.Detail);
        var error = Assert.Single(result.ValidationErrors);
        Assert.Contains("import.geometry_missing", error);
        Assert.Contains("Feature index 2", error);
        Assert.Contains("geometry", error);
        Assert.False(result.RequiresReconciliation);
    }

    [Theory]
    [InlineData("[\"One feature has no optional name.\"]", "One feature has no optional name.")]
    [InlineData("null", null)]
    public async Task CompletedImportPreservesWarningsAndPhysicalTable(string warnings, string? expected)
    {
        using var handler = new ImportHandler
        {
            RawResponse = "{\"success\":true,\"sourceSrid\":2193,\"storedSrid\":2193,\"reprojected\":false,\"featureCount\":1,\"tableName\":\"projected\",\"physicalTableName\":\"physical_projected\",\"schema\":\"imports\",\"warnings\":" + warnings + "}"
        };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("Imported", result.State);
        Assert.Equal(1, result.FeatureCount);
        Assert.Equal("physical_projected", result.PhysicalTableName);
        Assert.Equal("imports", result.Schema);
        if (expected is null) Assert.Empty(result.Warnings);
        else Assert.Equal(expected, Assert.Single(result.Warnings));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, 4326)]
    [InlineData(2193, null)]
    [InlineData(2193, 4326)]
    public async Task ImportSendsOnlyExplicitSourceAndTargetChoices(int? source, int? target)
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var operation = new HonuaServerConsoleFileImportOperation(client, new Authority());
        var result = await operation.ImportAsync(Command(source, target));
        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("/prefix/api/v1/admin/import/upload", handler.Path);
        Assert.Equal("operator-environment", handler.Binding);
        Assert.Equal(source?.ToString(), handler.Fields.GetValueOrDefault("SourceSrid"));
        Assert.Equal(target?.ToString(), handler.Fields.GetValueOrDefault("TargetSrid"));
        Assert.Equal("projected", handler.Fields["TableName"]);
        Assert.Equal("public", handler.Fields["TargetSchema"]);
        Assert.Equal(target ?? source ?? 2193, result.StoredSrid);
        Assert.Equal(target is not null && target != (source ?? 2193), result.Reprojected);
    }

    [Fact]
    public async Task PreviewReadsLayerChoicesAndRequestsTheSelectedLayer()
    {
        using var handler = new ImportHandler
        {
            RawResponse = """
                {"coordinateSystem":{"detectedSrid":3857,"sourceCrsDeclared":true,"detectionMethod":"file-metadata","detectedCrs":{"code":3857,"name":"WGS 84 / Pseudo-Mercator"},"effectiveSourceSrid":3857,"storedSrid":3857,"reprojected":false,"requiresSourceOverride":false},"availableLayers":["routes","stations"],"layers":[{"name":"routes","geometryType":"LINESTRING","srid":4326},{"name":"stations","geometryType":"POINT","srid":3857}],"previewedLayer":"stations"}
                """
        };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .PreviewAsync([1], "two.gpkg", sourceLayer: "stations");
        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("stations", handler.Fields["SourceLayer"]);
        Assert.Equal("stations", result.PreviewedLayer);
        Assert.Equal(["routes", "stations"], result.Layers.Select(layer => layer.Name).ToArray());
        Assert.Equal(3857, result.Layers[1].Srid);
        Assert.Equal("POINT", result.Layers[1].GeometryType);
        Assert.Equal(3857, ConsoleFileImportLayerChoice.ActiveSystem(result, "stations")!.DetectedSrid);
        Assert.Equal(4326, ConsoleFileImportLayerChoice.ActiveSystem(result, "routes")!.DetectedSrid);
        Assert.False(ConsoleFileImportLayerChoice.Applies(result, "routes"));
    }

    [Fact]
    public async Task ImportNamesTheChosenLayerAndHidesTheApiField()
    {
        using var handler = new ImportHandler
        {
            RawResponse = """{"success":false,"errorMessage":"This GeoPackage has 2 feature layers (routes, stations); choose one with sourceLayer."}"""
        };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var command = Command(null, null);
        command = command with { SourceLayer = "stations" };
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(command);
        Assert.False(result.Succeeded);
        Assert.Equal("stations", handler.Fields["SourceLayer"]);
        Assert.Equal("Choose one layer in this file before importing.", result.Detail);
        Assert.DoesNotContain("sourceLayer", result.Detail);
    }

    [Fact]
    public async Task ChangedAuthorityRefusesImportBeforeTransport()
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var operation = new HonuaServerConsoleFileImportOperation(client, new Authority { Current = false });
        var result = await operation.ImportAsync(Command(null, null));
        Assert.False(result.Succeeded);
        Assert.Null(handler.Path);
    }

    [Fact]
    public async Task ChangedAuthorityDiscardsPreview()
    {
        var authority = new Authority();
        using var handler = new ImportHandler { OnSend = () => authority.Current = false };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, authority).PreviewAsync([1], "projected.gpkg");
        Assert.False(result.Succeeded);
        Assert.Null(result.CoordinateSystem);
        Assert.Null(result.AuthorityBinding);
    }

    [Fact]
    public async Task LostImportResponseMustNotInviteRetry()
    {
        using var handler = new ImportHandler { LoseResponse = true };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));
        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("Do not import the file again yet", result.Detail);
    }

    [Fact]
    public async Task LookupIsBoundEncodedAndLimited()
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .SearchCoordinateSystemsAsync("NZGD2000 / New Zealand", "operator-environment");
        Assert.True(result.IsAllowed, result.Message);
        Assert.Equal(2193, Assert.Single(result.Value!.Items).Code);
        Assert.Equal("/prefix/api/v1/admin/coordinate-systems?q=NZGD2000%20%2F%20New%20Zealand&limit=20", handler.Path);
        Assert.Equal("operator-environment", handler.Binding);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(null, -1)]
    public async Task InvalidCoordinateChoicesNeverReachTransport(int? source, int? target)
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(source, target));
        Assert.False(result.Succeeded);
        Assert.Null(handler.Path);
    }

    [Fact]
    public async Task ImportWithoutReviewedAuthorityCannotRun()
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .ImportAsync(Command(null, null) with { AuthorityBinding = null });
        Assert.False(result.Succeeded);
        Assert.Null(handler.Path);
    }

    [Fact]
    public async Task ChangedAuthorityAfterImportLeavesTheOriginalOutcomeUnverified()
    {
        var authority = new Authority();
        using var handler = new ImportHandler { OnSend = () => authority.Current = false };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, authority).ImportAsync(Command(null, null));
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.NotNull(handler.Path);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(503)]
    public async Task ServerRefusalPreservesItsReason(int status)
    {
        using var handler = new ImportHandler { Status = (HttpStatusCode)status };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var operation = new HonuaServerConsoleFileImportOperation(client, new Authority());
        var result = await operation.PreviewAsync([1], "projected.gpkg");
        Assert.False(result.Succeeded);
        Assert.Contains("registry unavailable", result.Detail);
        Assert.Null(result.AuthorityBinding);
    }

    [Fact]
    public async Task ChangedAuthorityDiscardsLookupResults()
    {
        var authority = new Authority();
        using var handler = new ImportHandler { OnSend = () => authority.Current = false };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, authority)
            .SearchCoordinateSystemsAsync("2193", "operator-environment");
        Assert.False(result.IsAllowed);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task EmptyLookupDoesNotCallTransport(string query)
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .SearchCoordinateSystemsAsync(query, "operator-environment");
        Assert.False(result.IsAllowed);
        Assert.Null(handler.Path);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task MalformedImportResponseDoesNotInviteAnotherMutation(string payload)
    {
        using var handler = new ImportHandler { RawResponse = payload };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));
        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("Do not import the file again yet", result.Detail);
    }

    [Theory]
    [InlineData(2193, 2193, false)]
    [InlineData(3857, 4326, true)]
    [InlineData(2193, 4326, false)]
    public async Task CompletedImportWithDifferentCoordinatesCannotInviteRetry(int source, int stored, bool reprojected)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        { success = true, sourceSrid = source, storedSrid = stored, reprojected, tableName = "projected" });
        using var handler = new ImportHandler { RawResponse = payload };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, 4326));

        Assert.False(result.Succeeded);
        Assert.Contains("different coordinate system", result.State, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("original", result.Detail);
    }

    [Fact]
    public async Task NullPreviewWarningsCannotCrashTheImportPage()
    {
        const string payload = """{"coordinateSystem":{"detectedSrid":2193,"sourceCrsDeclared":true,"detectionMethod":"file-metadata","effectiveSourceSrid":2193,"storedSrid":2193,"reprojected":false,"requiresSourceOverride":false},"warnings":null}""";
        using var handler = new ImportHandler { RawResponse = payload };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).PreviewAsync([1], "projected.gpkg");

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Warnings);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, """{"title":"Request payload exceeds maximum allowed size","detail":"Maximum payload size is 10,485,760 bytes"}""")]
    [InlineData(HttpStatusCode.BadRequest, """{"detail":"File size exceeds maximum allowed size of 10,485,760 bytes."}""")]
    public async Task PreviewSizeCeilingKeepsTheBindingAndRequiresAnExplicitSource(HttpStatusCode status, string body)
    {
        using var handler = new ImportHandler { Status = status, RawResponse = body };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).PreviewAsync([1, 2, 3], "large.gpkg");

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal("unknown", result.CoordinateSystem!.DetectionMethod);
        Assert.True(result.CoordinateSystem.RequiresSourceOverride);
        Assert.Null(result.CoordinateSystem.EffectiveSourceSrid);
        Assert.Null(result.CoordinateSystem.DetectedSrid);
        Assert.Equal("operator-environment", result.AuthorityBinding);
        Assert.Contains(ConsoleFileImportPreview.PreviewTooLargeWarning, result.Warnings);
        Assert.Equal("/prefix/api/v1/admin/import/preview", handler.Path);
    }

    [Fact]
    public async Task PayloadTooLargeWithoutASizePhraseStillRequiresAnExplicitSource()
    {
        using var handler = new ImportHandler { Status = HttpStatusCode.RequestEntityTooLarge, RawResponse = "<html>413</html>" };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).PreviewAsync([1, 2, 3], "large.gpkg");

        Assert.True(result.Succeeded, result.Detail);
        Assert.DoesNotContain("maximum", result.Detail ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal("unknown", result.CoordinateSystem!.DetectionMethod);
        Assert.True(result.CoordinateSystem.RequiresSourceOverride);
        Assert.Null(result.CoordinateSystem.EffectiveSourceSrid);
        Assert.Null(result.CoordinateSystem.DetectedSrid);
        Assert.Equal("operator-environment", result.AuthorityBinding);
        Assert.Contains(ConsoleFileImportPreview.PreviewTooLargeWarning, result.Warnings);
    }

    [Fact]
    public async Task OrdinaryPreviewRejectionDoesNotBecomeAnExplicitSource()
    {
        using var handler = new ImportHandler { Status = HttpStatusCode.BadRequest, RawResponse = """{"detail":"Failed to preview file"}""" };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).PreviewAsync([1], "broken.gpkg");

        Assert.False(result.Succeeded);
        Assert.Null(result.AuthorityBinding);
        Assert.Null(result.CoordinateSystem);
        Assert.Equal("Failed to preview file.", result.Detail);
    }

    [Fact]
    public async Task PreviewRejectionWithReasonsOnlyInTheFieldErrorsShowsThem()
    {
        const string problem = """{"title":"Validation failed.","errors":{"sourceLayer":["Unknown source layer."]}}""";
        using var handler = new ImportHandler { Status = HttpStatusCode.BadRequest, RawResponse = problem };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).PreviewAsync([1], "roads.gpkg");

        Assert.Equal("Validation failed. Unknown source layer.", result.Detail);
    }

    [Fact]
    public async Task ExplicitTargetCannotInventAnUnknownSource()
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .ImportAsync(Command(null, 4326) with { ExpectedSourceSrid = null });

        Assert.False(result.Succeeded);
        Assert.Null(handler.Path);
    }

    private static HonuaAdminOperateHttpClient Client(HttpClient http) => new(http, new(new Uri("https://fixture.invalid/prefix/")));

    private static ConsoleFileImportCommand Command(int? source, int? target) => new()
    {
        FileContent = [1, 2, 3],
        FileName = "projected.gpkg",
        TableName = "projected",
        TargetSchema = "public",
        AuthorityBinding = "operator-environment",
        SourceSrid = source,
        TargetSrid = target,
        ExpectedSourceSrid = 2193
    };

    private sealed class Authority : IConsoleAuthorityBindingValidator
    {
        public bool Current { get; set; } = true;
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("operator-environment");
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(Current && binding == "operator-environment");
    }

    private sealed class ImportHandler : HttpMessageHandler
    {
        public string? RawResponse { get; init; }
        public string MediaType { get; init; } = "application/json";
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public bool HasCoordinateSystem { get; init; } = true;
        public bool OmitStoredCoordinates { get; init; }
        public bool LoseResponse { get; init; }
        public Action? OnSend { get; init; }
        public string? Path { get; private set; }
        public string? Binding { get; private set; }
        public Dictionary<string, string> Fields { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Path = request.RequestUri!.PathAndQuery;
            Binding = request.Options.TryGetValue(ConsoleAuthorityRequestOptions.Expected, out var binding) ? binding : null;
            if (request.Content is MultipartFormDataContent form)
                foreach (var part in form)
                    Fields[part.Headers.ContentDisposition!.Name!.Trim('"')] = await part.ReadAsStringAsync(cancellationToken);
            OnSend?.Invoke();
            if (LoseResponse) throw new HttpRequestException("response lost");
            if (Status != HttpStatusCode.OK)
                return new(Status) { Content = new StringContent(RawResponse ?? """{"message":"registry unavailable"}""", System.Text.Encoding.UTF8, MediaType) };
            if (RawResponse is { } raw) return new(HttpStatusCode.OK) { Content = new StringContent(raw) };
            if (Path.Contains("coordinate-systems", StringComparison.Ordinal))
                return Json(new { items = new[] { Crs }, hasMore = false });
            if (Path.EndsWith("preview", StringComparison.Ordinal))
                return Json(new
                {
                    coordinateSystem = HasCoordinateSystem ? new
                    {
                        detectedSrid = 2193,
                        sourceCrsDeclared = true,
                        detectionMethod = "file-metadata",
                        detectedCrs = Crs,
                        effectiveSourceSrid = 2193,
                        targetSrid = (int?)null,
                        storedSrid = 2193,
                        reprojected = false,
                        requiresSourceOverride = false
                    } : null
                });
            var sourceSrid = Fields.TryGetValue("SourceSrid", out var source) ? int.Parse(source, System.Globalization.CultureInfo.InvariantCulture) : 2193;
            var storedSrid = Fields.TryGetValue("TargetSrid", out var target) ? int.Parse(target, System.Globalization.CultureInfo.InvariantCulture) : sourceSrid;
            return OmitStoredCoordinates
                ? Json(new { success = true, featureCount = 2, tableName = "projected" })
                : Json(new { success = true, featureCount = 2, tableName = "projected", sourceSrid, storedSrid, reprojected = sourceSrid != storedSrid });
        }

        private static object Crs => new { code = 2193, name = "NZGD2000 / New Zealand Transverse Mercator 2000", unit = "metre", area = "New Zealand" };
        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
