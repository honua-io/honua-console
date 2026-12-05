using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class ImportCoordinateSystemRenderTests
{
    [Fact]
    public void DetectedSystemDefaultsToKeepSource()
    {
        using var context = new BunitContext();
        var import = Register(context);
        var changed = new List<ConsoleFileImportCoordinates?>();
        var step = context.Render<ImportCoordinateSystemStep>(parameters => parameters
            .Add(component => component.CoordinateSystem, import.System)
            .Add(component => component.AuthorityBinding, "operator-environment")
            .Add(component => component.Changed, value => changed.Add(value)));
        Assert.Contains("EPSG:2193", step.Find("[data-import-detected-system]").TextContent);
        Assert.Contains("New Zealand", step.Markup);
        Assert.True(step.FindAll("input[type=radio]")[0].HasAttribute("checked"));
        Assert.Equal(new ConsoleFileImportCoordinates(null, null), Assert.Single(changed));
        Assert.Empty(step.FindAll("select"));
    }

    [Fact]
    public void ReprojectionNeedsAnExplicitLookupChoice()
    {
        using var context = new BunitContext();
        var import = Register(context);
        ConsoleFileImportCoordinates? selected = null;
        var step = context.Render<ImportCoordinateSystemStep>(parameters => parameters
            .Add(component => component.CoordinateSystem, import.System)
            .Add(component => component.AuthorityBinding, "operator-environment")
            .Add(component => component.Changed, value => selected = value));
        step.FindAll("input[type=radio]")[1].Change(true);
        Assert.Null(selected);
        step.Find("input[placeholder='EPSG code or name']").Input("4326");
        step.Find("button").Click();
        step.Find("select[aria-label='Target coordinate system']").Change("4326");
        Assert.Equal(new ConsoleFileImportCoordinates(null, 4326), selected);
        step.FindAll("input[type=radio]")[0].Change(true);
        Assert.Equal(new ConsoleFileImportCoordinates(null, null), selected);
        Assert.Empty(step.FindAll("select"));
    }

    [Fact]
    public void UndeclaredSourceRequiresAChoiceEvenWhenReprojecting()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.System = new() { DetectionMethod = "unknown", RequiresSourceOverride = true };
        ConsoleFileImportCoordinates? selected = null;
        var step = context.Render<ImportCoordinateSystemStep>(parameters => parameters
            .Add(component => component.CoordinateSystem, import.System)
            .Add(component => component.AuthorityBinding, "operator-environment")
            .Add(component => component.Changed, value => selected = value));
        Assert.Null(selected);
        var source = step.FindComponent<CoordinateSystemPicker>();
        source.Find("input").Input("2193");
        source.Find("button").Click();
        source.Find("select").Change("2193");
        Assert.Equal(new ConsoleFileImportCoordinates(2193, null), selected);
        step.FindAll("input[type=radio]")[1].Change(true);
        Assert.Null(selected);
    }

    [Fact]
    public async Task ChangingQueryDiscardsAnInFlightSearch()
    {
        using var context = new BunitContext();
        var import = Register(context);
        var completion = new TaskCompletionSource<OperateSectionResult<HonuaAdminCoordinateSystemSearch>>();
        import.Search = completion.Task;
        var picker = context.Render<CoordinateSystemPicker>(parameters => parameters
            .Add(component => component.Label, "Target coordinate system")
            .Add(component => component.AuthorityBinding, "operator-environment"));
        picker.Find("input").Input("2193");
        var pending = picker.Find("button").ClickAsync(new());
        picker.Find("input").Input("4326");
        await context.Renderer.Dispatcher.InvokeAsync(() => completion.SetResult(import.Results));
        await pending;
        Assert.Empty(picker.FindAll("select"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileImportUsesPreviewAndNeverInventsATarget(bool enabled)
    {
        using var context = new BunitContext();
        var import = Register(context, enabled);
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        Assert.Equal(enabled ? "/operate/resources/import" : "/", registry.Current.Route);
        Assert.Equal(enabled ? 1 : 0, page.FindAll("section.console-panel[aria-labelledby]").Count);
        if (enabled)
        {
            Assert.Equal(2, registry.Current.Unsaved.ChangedFieldCount);
            Assert.Empty(registry.Current.Entities);
            Assert.DoesNotContain("projected.gpkg", System.Text.Json.JsonSerializer.Serialize(registry.Current));
            CatalogAdminPreview.Capture("data-import-file", page.Markup);
        }
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.NotNull(import.Command));
        Assert.Null(import.Command!.TargetSrid);
        Assert.Null(import.Command.SourceSrid);
        Assert.Equal("operator-environment", import.Command.AuthorityBinding);
        Assert.Equal("projected", System.Text.Encoding.UTF8.GetString(import.Command.FileContent));
        Assert.Equal("EPSG:2193", page.Find("[data-import-stored-system]").TextContent);
        Assert.Equal(0, registry.Current.Unsaved.ChangedFieldCount);
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        if (enabled) CatalogAdminPreview.Capture("data-import-file-complete", page.Markup);
    }

    [Fact]
    public void CompletedImportShowsWarningsAsTextAndKeepsThePublishAction()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = import.Outcome with
        {
            Schema = "import & data",
            PhysicalTableName = "physical+projected",
            Warnings = ["<b>One feature has no optional name.</b>"]
        };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[aria-label='Import warnings'] li")));
        Assert.Equal("<b>One feature has no optional name.</b>", page.Find("[aria-label='Import warnings'] li").TextContent);
        Assert.Empty(page.FindAll("[aria-label='Import warnings'] b"));
        Assert.Equal("projected", page.Find("[data-imported-table]").TextContent);
        Assert.Equal("import & data.physical+projected", page.Find("[data-imported-stored-table]").TextContent);
        Assert.EndsWith("/operate/publishing/quick?schema=import%20%26%20data&table=physical%2Bprojected",
            page.FindAll("a").Single(link => link.TextContent == "Publish this table").GetAttribute("href"));
    }

    [Fact]
    public void QueuedImportIsFollowedUntilTheServerReportsItsOutcome()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = ConsoleFileImportResult.Queued("projected", "import-9");
        import.JobReads.Enqueue(import.Outcome with { Detail = "Still importing: 2,500 feature(s) so far." });
        import.JobReads.Enqueue(new() { Succeeded = true, State = "Imported", TableName = "projected", FeatureCount = 5000, Detail = "Imported 5,000 feature(s)." });
        var page = context.Render<OperateImportFilePage>(parameters => parameters.Add(p => p.ImportJobPollInterval, TimeSpan.FromMilliseconds(10)));
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Equal("Imported", page.Find("[data-import-result-state]").GetAttribute("data-import-result-state")));
        Assert.Equal("projected", page.Find("[data-imported-table]").TextContent);
        Assert.Empty(import.JobReads);
    }

    [Fact]
    public void RejectedImportShowsValidationAndOffersNoPublishAction()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = new()
        {
            State = "Rejected",
            Detail = "GeoJSON feature is missing geometry.",
            ValidationErrors = ["Feature index 2, geometry — import.geometry_missing: GeoJSON feature is missing geometry."]
        };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[aria-label='Import validation errors'] li")));
        Assert.Contains("GeoJSON feature is missing geometry.", page.Find("[role='alert']").TextContent);
        Assert.Contains("Feature index 2, geometry", page.Find("[aria-label='Import validation errors']").TextContent);
        Assert.Empty(page.FindAll("[data-imported-table]"));
        Assert.DoesNotContain(page.FindAll("a"), link => link.TextContent == "Publish this table");
    }

    [Fact]
    public void NewFileDropsThePreviousChoices()
    {
        using var context = new BunitContext();
        var import = Register(context);
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.FindAll("input[type=radio]")[1].Change(true);
        var picker = page.FindComponent<CoordinateSystemPicker>();
        picker.Find("input").Input("4326");
        picker.Find("button").Click();
        picker.Find("select").Change("4326");
        import.System = new() { DetectionMethod = "unknown", RequiresSourceOverride = true };
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("unknown", "unknown.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("input[aria-label='Find source coordinate system']")));
        Assert.True(page.FindAll("input[type=radio]")[0].HasAttribute("checked"));
        Assert.True(page.Find("button.console-button:not(.console-button-secondary)").HasAttribute("disabled"));
        Assert.Null(import.Command);
    }

    [Fact]
    public void LostResponseLocksImportWithoutDiscardingTheReason()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = new() { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.Contains(ConsoleWriteOutcome.UnverifiedDetail, page.Markup));
        page.Find("[data-import-table-name]").Input("another_name");
        Assert.Contains(ConsoleWriteOutcome.UnverifiedDetail, page.Markup);
        Assert.True(page.Find("button.console-button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task FileBetweenPreviewAndUploadLimitsImportsAfterAnExplicitSource()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.UncheckedWhenLargerThanPreview = true;
        var page = context.Render<OperateImportFilePage>();
        const long size = 20L * 1024 * 1024;
        await page.InvokeAsync(() => page.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(
            new InputFileChangeEventArgs([new SizedFile("large.gpkg", size)])));

        page.WaitForAssertion(() => Assert.Contains(ConsoleFileImportPreview.PreviewTooLargeWarning, page.Markup));
        Assert.Equal(size, import.PreviewLength);
        Assert.True(page.Find("button.console-button:not(.console-button-secondary)").HasAttribute("disabled"));
        var source = page.FindComponent<CoordinateSystemPicker>();
        source.Find("input").Input("2193");
        source.Find("button").Click();
        source.Find("select").Change("2193");
        page.Find("button.console-button:not(.console-button-secondary)").Click();

        page.WaitForAssertion(() => Assert.NotNull(import.Command));
        Assert.Equal(2193, import.Command!.SourceSrid);
        Assert.Null(import.Command.ExpectedSourceSrid);
        Assert.Null(import.Command.TargetSrid);
        Assert.Equal("operator-environment", import.Command.AuthorityBinding);
        Assert.Equal(size, import.Command.FileContent.LongLength);
    }

    [Fact]
    public void ServerWithoutACoordinateSystemStillImportsTheFile()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.System = null!;
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("regions", "regions.gpkg"));
        page.WaitForAssertion(() => Assert.Contains("did not report a coordinate system", page.Markup));
        Assert.Empty(page.FindAll("[data-import-coordinate-system]"));
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.NotNull(import.Command));
        Assert.Null(import.Command!.SourceSrid);
        Assert.Null(import.Command.TargetSrid);
        Assert.Null(import.Command.ExpectedSourceSrid);
        Assert.Equal("operator-environment", import.Command.AuthorityBinding);
    }

    [Fact]
    public async Task OversizeFileExplainsTheLimitWithoutAnImpossibleRetry()
    {
        using var context = new BunitContext();
        Register(context);
        var page = context.Render<OperateImportFilePage>();
        await page.InvokeAsync(() => page.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(
            new InputFileChangeEventArgs([new UnreadableFile(101L * 1024 * 1024)])));

        Assert.Contains("100 MB", page.Markup);
        Assert.DoesNotContain("Choose it again and retry", page.Markup);
    }

    [Fact]
    public async Task UnreadableFileKeepsItsReadFailureReason()
    {
        using var context = new BunitContext();
        Register(context);
        var page = context.Render<OperateImportFilePage>();
        await page.InvokeAsync(() => page.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(
            new InputFileChangeEventArgs([new UnreadableFile(5)])));

        Assert.Contains("could not be read", page.Markup);
    }

    [Fact]
    public void MismatchedCoordinatesLockTheMutationAndKeepItsReason()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = new()
        {
            State = ConsoleFileImportResult.CoordinateSystemMismatchState,
            Detail = "Read the original environment to check the imported table.",
            StoredSrid = 3857,
            Reprojected = true
        };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("projected", "projected.gpkg"));
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.Contains("Check the imported coordinate system", page.Markup));
        page.Find("[data-import-table-name]").Input("another_name");

        Assert.Contains("Read the original environment", page.Markup);
        Assert.Equal("EPSG:3857", page.Find("[data-import-stored-system]").TextContent);
        Assert.True(page.Find("button.console-button").HasAttribute("disabled"));
        Assert.True(page.Find("input[type=file]").HasAttribute("disabled"));
        Assert.Empty(page.FindAll("a[href='/operate/publishing/quick']"));
    }

    [Fact]
    public void MultiLayerGeoPackageUsesTheChosenLayersCoordinateSystem()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Layers =
        [
            new("routes", "LINESTRING", 4326),
            new("stations", "POINT", 3857)
        ];
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("two", "two.gpkg"));
        page.WaitForAssertion(() => Assert.Equal("routes", page.Find("[data-import-layer]").GetAttribute("value") ?? page.Find("[data-import-layer]").TextContent));
        Assert.Contains("EPSG:4326", page.Find("[data-import-detected-system]").TextContent);
        Assert.Contains("LINESTRING", page.Find("[data-import-layer]").TextContent);
        Assert.Contains("stations", page.Find("[data-import-layer]").TextContent);

        page.Find("[data-import-layer]").Change("stations");
        page.WaitForAssertion(() => Assert.Contains("EPSG:3857", page.Find("[data-import-detected-system]").TextContent));
        Assert.Equal("stations", import.RequestedLayer);
        Assert.DoesNotContain("sourceLayer", page.Markup);

        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.NotNull(import.Command));
        Assert.Equal("stations", import.Command!.SourceLayer);
        Assert.Equal(3857, import.Command.ExpectedSourceSrid);
        Assert.Null(import.Command.SourceSrid);
    }

    [Fact]
    public void MultiLayerChoiceDoesNotApplyAnotherLayersCoordinateSystem()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Layers = [new("routes", null, null), new("stations", null, null)];
        import.System = new()
        {
            DetectedSrid = 4326,
            EffectiveSourceSrid = 4326,
            StoredSrid = 4326,
            DetectionMethod = "file-metadata",
            SourceCrsDeclared = true,
            DetectedCrs = new() { Code = 4326, Name = "WGS 84" }
        };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("two", "two.gpkg"));
        page.WaitForAssertion(() => Assert.Contains("EPSG:4326", page.Find("[data-import-detected-system]").TextContent));
        import.System = null;
        page.Find("[data-import-layer]").Change("stations");
        page.WaitForAssertion(() => Assert.Contains("was not reported", page.Find("[data-import-layer-system]").TextContent));
        Assert.Empty(page.FindAll("[data-import-detected-system]"));
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.Equal("stations", import.Command!.SourceLayer));
        Assert.Null(import.Command!.ExpectedSourceSrid);
        Assert.Null(import.Command.SourceSrid);
    }

    private sealed class UnreadableFile(long size) : IBrowserFile
    {
        public string Name => "projected.gpkg";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => size;
        public string ContentType => "application/octet-stream";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
            throw new IOException("The device could not read the selected file.");
    }

    private sealed class SizedFile(string name, long size) : IBrowserFile
    {
        public string Name => name;
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => size;
        public string ContentType => "application/octet-stream";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
            size > maxAllowedSize
                ? throw new InvalidOperationException("The selected file exceeds the read limit.")
                : new ZeroStream(size);
    }

    private sealed class ZeroStream(long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadInto(buffer.AsSpan(offset, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ReadInto(buffer.Span));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        private int ReadInto(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, length - _position);
            if (count <= 0) return 0;
            buffer[..count].Clear();
            _position += count;
            return count;
        }
    }

    private static ImportOperation Register(BunitContext context, bool enabled = false)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        var import = new ImportOperation();
        context.Services.AddSingleton<IConsoleFileImportOperation>(import);
        return import;
    }

    private sealed class ImportOperation : IConsoleFileImportOperation
    {
        public HonuaAdminImportCoordinateSystem? System { get; set; } = new()
        {
            DetectedSrid = 2193,
            EffectiveSourceSrid = 2193,
            StoredSrid = 2193,
            DetectionMethod = "file-metadata",
            SourceCrsDeclared = true,
            DetectedCrs = new() { Code = 2193, Name = "New Zealand Transverse Mercator 2000" }
        };
        public ConsoleFileImportCommand? Command { get; private set; }
        public ConsoleFileImportResult Outcome { get; set; } = new()
        { Succeeded = true, State = "Imported", StoredSrid = 2193, Reprojected = false, TableName = "projected" };
        public bool UncheckedWhenLargerThanPreview { get; set; }
        public long PreviewLength { get; private set; }
        public Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>>? Search { get; set; }
        public OperateSectionResult<HonuaAdminCoordinateSystemSearch> Results => OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Allowed(new()
        { Items = [new() { Code = 2193, Name = "New Zealand Transverse Mercator 2000" }, new() { Code = 4326, Name = "WGS 84" }] });
        public Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([".gpkg"]);
        public string? RequestedLayer { get; private set; }
        public IReadOnlyList<ConsoleFileImportLayer> Layers { get; set; } = [];
        public Task<ConsoleFileImportPreview> PreviewAsync(byte[] bytes, string name, CancellationToken cancellationToken = default, string? sourceLayer = null)
        {
            PreviewLength = bytes.LongLength;
            RequestedLayer = sourceLayer;
            if (UncheckedWhenLargerThanPreview && bytes.LongLength > 10L * 1024 * 1024)
                return Task.FromResult(new ConsoleFileImportPreview
                {
                    Succeeded = true,
                    State = "Source required",
                    CoordinateSystem = new() { DetectionMethod = "unknown", RequiresSourceOverride = true },
                    AuthorityBinding = "operator-environment",
                    Warnings = [ConsoleFileImportPreview.PreviewTooLargeWarning]
                });
            var previewed = sourceLayer ?? (Layers.Count > 0 ? Layers[0].Name : null);
            var system = System;
            if (system is not null && Layers.FirstOrDefault(layer => string.Equals(layer.Name, previewed, StringComparison.Ordinal)) is { Srid: int srid })
                system = system with
                {
                    DetectedSrid = srid,
                    EffectiveSourceSrid = srid,
                    StoredSrid = srid,
                    DetectedCrs = new() { Code = srid, Name = $"EPSG:{srid}" }
                };
            return Task.FromResult(system is null
                ? new ConsoleFileImportPreview { Succeeded = true, State = "Unchecked", AuthorityBinding = "operator-environment", Layers = Layers, PreviewedLayer = previewed }
                : new ConsoleFileImportPreview { Succeeded = true, CoordinateSystem = system, AuthorityBinding = "operator-environment", Layers = Layers, PreviewedLayer = previewed });
        }
        public Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(string query, string binding, CancellationToken cancellationToken = default) =>
            Search ?? Task.FromResult(Results);
        public Task<ConsoleFileImportResult> ImportAsync(ConsoleFileImportCommand command, CancellationToken cancellationToken = default)
        { Command = command; return Task.FromResult(Outcome); }
        public Queue<ConsoleFileImportResult> JobReads { get; } = new();
        public Task<ConsoleFileImportResult> ReadImportJobAsync(ConsoleFileImportResult pending, CancellationToken cancellationToken = default) =>
            Task.FromResult(JobReads.Count > 0 ? JobReads.Dequeue() : pending);
    }
}
