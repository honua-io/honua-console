using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerFilterOutcomeTests
{
    [Theory]
    [InlineData("status = 2", HttpStatusCode.Forbidden)]
    [InlineData("status = 2", HttpStatusCode.BadRequest)]
    [InlineData("status = 2", HttpStatusCode.NotImplemented)]
    [InlineData("", HttpStatusCode.ServiceUnavailable)]
    public void ASaveThatWasRefusedOrNotSentKeepsTheFilterThatWasRead(string expression, HttpStatusCode laterAnswer)
    {
        using var page = new FilterPage();
        page.Server.LaterAnswer = laterAnswer;

        page.Save(expression);

        Assert.StartsWith("Active", page.Header, StringComparison.Ordinal);
        Assert.Equal(expression, page.Entry);
        Assert.False(page.Panel.Find("[data-filter-clear]").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public void AClearWithoutAClearAnswerIsNotConfirmed(HttpStatusCode laterAnswer)
    {
        using var page = new FilterPage();
        page.Server.LaterAnswer = laterAnswer;

        page.Clear();

        Assert.Equal("Not confirmed", page.Header);
    }

    [Fact]
    public void ARefusedSaveDoesNotCloseAnEarlierOpenOne()
    {
        using var page = new FilterPage();
        page.Server.LaterAnswer = HttpStatusCode.GatewayTimeout;
        page.Save("status = 2");

        page.Server.LaterAnswer = HttpStatusCode.Forbidden;
        page.Save("status = 3");

        Assert.Equal("Not confirmed", page.Header);
        Assert.Equal("status = 3", page.Entry);
    }

    private sealed class FilterPage : IDisposable
    {
        private readonly BunitContext _context = new();

        public FilterPage()
        {
            var address = new Uri("https://honua.example/");
            var client = new HttpClient(Server.Handler) { BaseAddress = address };
            _context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
            _context.Services.AddSingleton<IConsoleLayerFieldsOperation>(new FakeFieldsOperation(new() { Bound = true, LayerId = 1, Fields = [new() { Name = "status", Type = "String" }] }));
            _context.Services.AddSingleton<IConsoleLayerFilterOperation>(new HonuaServerConsoleLayerFilterOperation(
                new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address))));
            Panel = _context.Render<LayerFieldsAndFilterPanel>(parameters => parameters.Add(panel => panel.LayerId, 1));
            Panel.WaitForAssertion(() => Assert.StartsWith("Active", Header, StringComparison.Ordinal));
        }

        public FilterServer Server { get; } = new();

        public IRenderedComponent<LayerFieldsAndFilterPanel> Panel { get; }

        public string Header => Panel.Find("[data-filter-current]").TextContent.Trim();

        public string? Entry => Panel.Find("[data-filter-expression]").GetAttribute("value");

        public void Save(string expression)
        {
            Panel.Find("[data-filter-expression]").Input(expression);
            Panel.Find("[data-filter-save]").Click();
            Panel.WaitForElement("[data-filter-result]");
        }

        public void Clear()
        {
            Panel.Find("[data-filter-clear]").Click();
            Panel.Find("[data-console-confirm-accept]").Click();
            Panel.WaitForElement("[data-filter-result]");
        }

        public void Dispose() => _context.Dispose();
    }

    private sealed class FilterServer
    {
        private const string Stored = """
            { "success": true, "data": { "layerId": 1, "permanentFilter": { "expression": "status = 1", "language": "arcgis-sql" } } }
            """;

        public FilterServer() => Handler = new DelegateHttpHandler((_, _) =>
            Task.FromResult(ScriptedHttpHandler.Response(LaterAnswer ?? HttpStatusCode.OK, LaterAnswer is null ? Stored : "{}")));

        public DelegateHttpHandler Handler { get; }

        // Once set, every read and write gets this answer.
        public HttpStatusCode? LaterAnswer { get; set; }
    }
}
