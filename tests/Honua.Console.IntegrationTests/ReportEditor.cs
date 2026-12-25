using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

internal sealed class ReportEditor : IDisposable
{
    private readonly BunitContext _context = new();

    public ReportEditor(FakePublicationServer? server = null)
    {
        Server = server ?? new();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        var baseUri = new Uri("https://honua.test");
        var client = new HonuaContentPublicationHttpClient(new HttpClient(Server) { BaseAddress = baseUri }, new(baseUri));
        _context.AddConsoleNotifications();
        _context.Services.AddSingleton<IStudioReportPublicationDataSource>(new HonuaServerStudioReportPublicationDataSource(client));
        var navigation = _context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("publicationId", FakePublicationServer.PublicationId));
        Page = _context.Render<StudioReportBuilderPage>();
        Page.WaitForElement("[data-report-publication]");
    }

    public FakePublicationServer Server { get; }

    public IRenderedComponent<StudioReportBuilderPage> Page { get; }

    public NavigationManager Navigation => _context.Services.GetRequiredService<NavigationManager>();

    public IReadOnlyList<ConsoleNotification> Notifications =>
        _context.Services.GetRequiredService<IConsoleNotificationService>().Notifications;

    public bool IsDirty => Page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty;

    public AngleSharp.Dom.IElement Button(string text) =>
        Page.FindAll("button").Single(button => button.TextContent.Trim() == text);

    public void Click(string text)
    {
        var button = Button(text);
        Assert.False(button.HasAttribute("disabled"), $"'{text}' is disabled");
        if (button.GetAttribute("type") == "submit")
        {
            Page.Find("form").Submit();
        }
        else
        {
            button.Click();
        }

        Page.WaitForState(() => !Page.FindAll("button").First(candidate => candidate.TextContent.Trim() == "New report").HasAttribute("disabled"));
    }

    public void Confirm(string text)
    {
        Click(text);
        Page.FindAll("[data-console-confirm-accept]").SingleOrDefault()?.Click();
    }

    // A rollback asks first when there are unsaved edits.
    public void Change(string text)
    {
        Confirm(text);
        Page.WaitForState(() => Server.Changes.Count > 0 && !Button("New report").HasAttribute("disabled"));
    }

    public void Dispose() => _context.Dispose();
}
