using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

internal static class VersionPages
{
    public const string Refusal = """
        { "error": { "code": 403, "message": "Forbidden", "details": ["You do not own this version.", "CorrelationId: 0HN1", "Timestamp: 2026-12-24T10:00:00Z"] } }
        """;

    public const string OneVersion = """
        { "versions": [ { "versionGuid": "review", "versionName": "Review", "owner": "alex", "access": "private", "status": "active", "description": "Parcels" } ] }
        """;

    public const string PublicVersion = """
        { "versions": [ { "versionGuid": "review", "versionName": "Review", "owner": "alex", "access": "public", "status": "active", "description": "Parcels" } ] }
        """;

    public const string OneConflict = """
        { "success": true, "hasConflicts": true, "conflicts": [ { "layerId": 3, "objectId": 42, "conflictType": "attribute",
          "fieldDiffs": [ { "name": "owner", "base": "a", "default": "b", "version": "" } ] } ] }
        """;

    public const string NoConflicts = """{ "success": true, "hasConflicts": false, "conflicts": [] }""";

    public static void SaveAccess(IRenderedComponent<OperateVersionsPage> page, string access)
    {
        page.Find("[data-version-access]").Change(access);
        page.Find("[data-submit-version]").Click();
    }

    public static IRenderedComponent<OperateVersionsPage> LoadVersions(BunitContext context)
    {
        var page = context.Render<OperateVersionsPage>();
        page.Find("[data-service-id-input]").Change("parcels");
        page.Find("[data-load-versions]").Click();
        page.WaitForElement("[data-version-row]");
        return page;
    }

    public static BunitContext Context(Func<string, string> answer, List<string>? sentForms = null) =>
        Context(path => Task.FromResult(answer(path)), sentForms);

    public static BunitContext Context(Func<string, Task<string>> answer, List<string>? sentForms = null)
    {
        var context = new BunitContext();
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IVersionManagementOperation>(Operation(new DelegateHttpHandler(async (request, _) =>
        {
            if (request.Content is { } form) sentForms?.Add(await form.ReadAsStringAsync());
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, await answer(request.RequestUri!.AbsolutePath));
        })));
        return context;
    }

    public static DelegateHttpHandler Answering(string answer) =>
        new((_, _) => Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, answer)));

    public static HonuaServerVersionManagementOperation Operation(HttpMessageHandler handler) =>
        new(new HonuaVersionManagementHttpClient(new HttpClient(handler), new HonuaVersionManagementClientOptions(new Uri("https://honua.example/"))));
}

internal sealed class VersionServer
{
    public string Stored { get; set; } = VersionPages.OneVersion;

    // An empty answer does not say whether the alter was stored.
    public string AlterAnswer { get; set; } = string.Empty;

    public List<string> Sent { get; } = [];

    public string Answer(string path) => path.EndsWith("/versions", StringComparison.Ordinal) ? Stored : AlterAnswer;
}
