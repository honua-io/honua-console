using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleOverhaulShellAndSettingsTests
{
    [Fact]
    public void OverhaulStylesheetRegisteredAndDevDemoPageRemoved()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var shellDir = Path.Combine(root, "src", "Honua.Console.Shell");
        var mainCss = File.ReadAllText(Path.Combine(shellDir, "wwwroot", "honua-console.css"));

        Assert.Contains("@import url(\"css/console-overhaul.css\");", mainCss, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(shellDir, "wwwroot", "css", "console-overhaul.css")));
        Assert.False(File.Exists(Path.Combine(shellDir, "Pages", "UnsavedChangesGuardDemoPage.razor")));
    }

    internal sealed class OverhaulTransitionDataSource : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace(
                Connections: [new OperateConnectionSummary("c1", "Maui PostGIS", "PostgreSQL/PostGIS", "localhost", "honua", "Healthy", "now", null)],
                ResourceEdits: [],
                Services: [],
                SettingsChanges: [new OperateSettingsChange("s1", "License", "Edition", "Enterprise", "Server", false, "None", "/api/v1/admin/license")],
                CapabilityStates: []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(null);
    }
}
