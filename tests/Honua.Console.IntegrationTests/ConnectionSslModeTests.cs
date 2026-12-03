using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static Honua.Console.IntegrationTests.ConnectionRenderTestSupport;

namespace Honua.Console.IntegrationTests;

public sealed class ConnectionSslModeTests
{
    private static readonly string[] EncryptingModes = ["Require", "VerifyCa", "VerifyFull"];

    [Fact]
    public async Task UntouchedForm_RequiresEncryptedTransport()
    {
        using var context = Context(enabled: false);
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var operations = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("operate/connections/new");
        var page = context.Render<OperateConnectionNewPage>();
        page.Find("input[placeholder='prod-postgis']").Input("parcels");
        page.Find("input[placeholder='db-prod.honua.internal']").Input("db.example");
        page.Find("input[placeholder='honua_geo']").Input("spatial");
        page.Find("input[placeholder='honua_reader']").Input("reader");
        page.Find("input[type=password]").Input("fixture-password");

        var pending = page.FindAll("button").Single(button => button.TextContent.Trim() == "Create connection").ClickAsync(new());
        await page.InvokeAsync(() => operations.Create.SetResult(new() { Succeeded = true, State = "Created", ConnectionId = "c1" }));
        await pending;

        var command = Assert.Single(operations.CreatedCommands);
        Assert.Equal("Require", command.SslMode);
        Assert.True(command.SslRequired);
    }

    [Theory]
    [InlineData("Disable")]
    [InlineData("Allow")]
    [InlineData("Prefer")]
    [InlineData("Require")]
    [InlineData("VerifyCa")]
    [InlineData("VerifyFull")]
    public async Task EveryOfferedMode_SendsAPairTheServerAccepts(string mode)
    {
        var handler = new RecordingHandler("""{"success":true,"data":{"connectionId":"00000000-0000-0000-0000-000000000000","connectionName":"parcels","isHealthy":true}}""");
        var operation = Operation(handler);

        await operation.TestAsync(Draft(mode));

        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal(mode, body.GetProperty("sslMode").GetString());
        var required = body.GetProperty("sslRequired").GetBoolean();
        Assert.True(!required || EncryptingModes.Contains(mode), $"{mode} with sslRequired={required} is refused by honua-server");
        Assert.Equal(EncryptingModes.Contains(mode), required);
    }

    [Fact]
    public async Task FailedTestWithoutEncryption_SuggestsRequire()
    {
        var operation = Operation(new RecordingHandler("""{"success":true,"data":{"connectionId":"00000000-0000-0000-0000-000000000000","connectionName":"parcels","isHealthy":false,"message":"Connection test failed"}}"""));

        var outcome = await operation.TestAsync(Draft("Disable"));

        Assert.False(outcome.IsHealthy);
        Assert.Contains("Connection test failed", outcome.Detail, StringComparison.Ordinal);
        Assert.Contains("Require", outcome.Detail, StringComparison.Ordinal);
    }

    private static ConsoleConnectionCreateCommand Draft(string mode) => new()
    {
        Name = "parcels",
        Host = "db.example",
        Port = 5432,
        DatabaseName = "spatial",
        Username = "reader",
        Password = "fixture-password",
        SslMode = mode
    };

    private static HonuaServerConsoleConnectionCreateOperation Operation(RecordingHandler handler) =>
        new(new HonuaAdminOperateHttpClient(new HttpClient(handler), new HonuaAdminOperateClientOptions(new Uri("https://server.example/"))));

    private sealed class RecordingHandler(string response) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
