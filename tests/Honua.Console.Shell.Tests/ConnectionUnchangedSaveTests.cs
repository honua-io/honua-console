using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConnectionUnchangedSaveTests
{
    private const string ConnectionId = "44444444-0000-4000-8000-000000000004";

    [Fact]
    public void ASecretConnectionWithoutAPortSavesAnotherFieldAndSaysWhereThePortComesFrom()
    {
        var server = new StoredConnectionServer(SecretConnection(port: 0));
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, server);

        page.Find("[data-edit-description]").Change("Parcels, read only");
        page.Find("[data-connection-edit-save]").Click();

        Assert.Equal("Connection settings saved.", page.Find("[data-connection-edit-result] p:last-child").TextContent);
        AssertOnlyDescriptionChanged(server);
        Assert.Empty(page.FindAll("[data-edit-port]"));
        Assert.Contains("Set by the secret", page.Find("[data-edit-port-from-secret]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("reference):0", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AManagedConnectionKeepsEveryOtherStoredFieldWhenOneIsEdited()
    {
        using var ctx = new BunitContext();
        var page = SaveDescriptionAndCheckTheRest(ctx, ManagedConnection());

        Assert.Empty(page.FindAll("[data-edit-port-must-match]"));
    }

    [Fact]
    public void ASecretConnectionWithItsOwnPortKeepsItAndSaysThatItMustMatch()
    {
        using var ctx = new BunitContext();
        var page = SaveDescriptionAndCheckTheRest(ctx, SecretConnection(port: 6432));

        Assert.Contains("same as the port in the secret", page.Find("[data-edit-port-must-match]").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[data-edit-port]", "")]
    [InlineData("[data-edit-port]", "0")]
    [InlineData("[data-edit-port]", "70000")]
    [InlineData("[data-edit-password]", "  ")]
    [InlineData("[data-edit-host]", "")]
    [InlineData("[data-edit-database]", " ")]
    public void AValueThatCannotBeStoredIsRefusedInsteadOfDropped(string field, string value)
    {
        var server = new StoredConnectionServer(ManagedConnection());
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, server);

        page.Find(field).Change(value);
        page.Find("[data-connection-edit-save]").Click();

        Assert.Contains("Nothing was changed", page.Find("[data-connection-edit-result]").TextContent, StringComparison.Ordinal);
        Assert.Null(server.LastUpdate);
    }

    [Fact]
    public void ChangedFieldsAreAllSent()
    {
        var server = new StoredConnectionServer(ManagedConnection());
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, server);

        page.Find("[data-edit-host]").Change("new-db.internal");
        page.Find("[data-edit-port]").Change("6433");
        page.Find("[data-edit-database]").Change("parcels_next");
        page.Find("[data-edit-username]").Change("reader_next");
        page.Find("[data-edit-password]").Change("fixture-only");
        page.Find("[data-edit-ssl-mode]").Change("Disable");
        page.Find("[data-edit-description]").Change("");
        page.Find("[data-edit-active]").Change(true);
        page.Find("[data-connection-edit-save]").Click();

        var expected = new JsonObject
        {
            ["host"] = "new-db.internal",
            ["port"] = 6433,
            ["databaseName"] = "parcels_next",
            ["username"] = "reader_next",
            ["password"] = "fixture-only",
            ["sslMode"] = "Disable",
            ["sslRequired"] = false,
            ["description"] = "",
            ["isActive"] = true
        };
        Assert.True(JsonNode.DeepEquals(expected, server.LastUpdate), server.LastUpdate?.ToJsonString());
    }

    [Fact]
    public void SettingsThatCannotBeReadAreNotOfferedForEditing()
    {
        var server = new StoredConnectionServer(ManagedConnection()) { DetailUnavailable = true };
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, server);

        Assert.Empty(page.FindAll("[data-connection-edit-save], [data-edit-active]"));
        Assert.Contains("could not be read", page.Find("[data-edit-settings-unread]").TextContent, StringComparison.Ordinal);

        server.DetailUnavailable = false;
        page.Find("[data-edit-settings-unread] button").Click();

        Assert.Equal("Parcels", page.Find("[data-edit-description]").GetAttribute("value"));
        Assert.False(page.Find("[data-edit-active]").HasAttribute("checked"));
    }

    [Fact]
    public void ATestOfTheConnectionKeepsAnOpenEdit()
    {
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, new StoredConnectionServer(ManagedConnection()));

        page.Find("[data-edit-description]").Change("Parcels, read only");
        page.Find("[data-connection-test]").Click();

        page.WaitForElement("[data-connection-test-result]");
        Assert.Equal("Parcels, read only", page.Find("[data-edit-description]").GetAttribute("value"));
    }

    [Fact]
    public async Task ChangesTypedDuringASaveStayAndAreComparedWithWhatWasSaved()
    {
        var pendingUpdate = new TaskCompletionSource();
        var server = new StoredConnectionServer(ManagedConnection()) { UpdateMayFinish = pendingUpdate.Task };
        using var ctx = new BunitContext();
        var page = OpenEditor(ctx, server);
        page.Find("[data-edit-description]").Change("First");
        var save = page.Find("[data-connection-edit-save]").ClickAsync(new());

        await page.Find("[data-connection-test]").ClickAsync(new());
        page.Find("[data-edit-description]").Change("Parcels");
        page.Find("[data-edit-active]").Change(true);
        pendingUpdate.SetResult();
        await save;
        Assert.Equal("First", server.Stored["description"]!.GetValue<string>());
        Assert.Equal("Parcels", page.Find("[data-edit-description]").GetAttribute("value"));

        await page.Find("[data-connection-edit-save]").ClickAsync(new());
        Assert.Equal("Parcels", server.Stored["description"]!.GetValue<string>());
        Assert.True(server.Stored["isActive"]!.GetValue<bool>());
    }

    private static IRenderedComponent<OperateConnectionDetailPage> SaveDescriptionAndCheckTheRest(BunitContext ctx, JsonObject connection)
    {
        var server = new StoredConnectionServer(connection);
        var page = OpenEditor(ctx, server);

        page.Find("[data-edit-description]").Change("Parcels, read only");
        page.Find("[data-connection-edit-save]").Click();

        AssertOnlyDescriptionChanged(server);
        return page;
    }

    private static void AssertOnlyDescriptionChanged(StoredConnectionServer server)
    {
        var expected = server.Original.DeepClone().AsObject();
        expected["description"] = "Parcels, read only";
        Assert.True(JsonNode.DeepEquals(expected, server.Stored), server.Stored.ToJsonString());
        Assert.True(
            JsonNode.DeepEquals(new JsonObject { ["description"] = "Parcels, read only" }, server.LastUpdate),
            server.LastUpdate?.ToJsonString());
    }

    private static IRenderedComponent<OperateConnectionDetailPage> OpenEditor(BunitContext ctx, StoredConnectionServer server)
    {
        var client = new HonuaAdminOperateHttpClient(new HttpClient(server), new(new Uri("https://server.example")));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new HonuaServerOperateTransitionDataSource(client));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(new HonuaServerConsoleConnectionCreateOperation(client));
        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, ConnectionId));
        page.WaitForElement("[data-connection-edit-toggle]").Click();
        return page;
    }

    // SSL is not required although the mode encrypts, and the connection is off: neither is what the form starts from.
    private static JsonObject ManagedConnection() => new()
    {
        ["connectionId"] = ConnectionId,
        ["name"] = "parcels",
        ["description"] = "Parcels",
        ["host"] = "db.internal",
        ["port"] = 5433,
        ["databaseName"] = "parcels",
        ["username"] = "reader",
        ["provider"] = "postgis",
        ["sslRequired"] = false,
        ["sslMode"] = "Require",
        ["storageType"] = "encrypted",
        ["credentialReference"] = null,
        ["isActive"] = false,
        ["healthStatus"] = "Healthy",
        ["lastHealthCheck"] = "2026-12-01T00:00:00+00:00",
        ["createdAt"] = "2026-11-01T00:00:00+00:00",
        ["createdBy"] = "operator",
        ["encryptionVersion"] = 3,
        ["updatedAt"] = "2026-12-02T00:00:00+00:00",
        ["addedByANewerServer"] = new JsonObject { ["poolSize"] = 12 }
    };

    private static JsonObject SecretConnection(int port)
    {
        var connection = ManagedConnection();
        connection["host"] = ScriptedConnectionHandler.FromSecretReference;
        connection["databaseName"] = ScriptedConnectionHandler.FromSecretReference;
        connection["username"] = ScriptedConnectionHandler.FromSecretReference;
        connection["port"] = port;
        connection["storageType"] = "secret";
        connection["credentialReference"] = "env:PARCELS_DB";
        return connection;
    }

    // Follows the server's update: a field that is left out keeps its value, and a sent port must be a valid one.
    private sealed class StoredConnectionServer(JsonObject connection) : HttpMessageHandler
    {
        public JsonObject Original { get; } = connection.DeepClone().AsObject();

        public JsonObject Stored { get; } = connection;

        public JsonObject? LastUpdate { get; private set; }

        public bool DetailUnavailable { get; set; }

        public Task UpdateMayFinish { get; init; } = Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimEnd('/');
            if (request.Method == HttpMethod.Put)
            {
                await UpdateMayFinish;
                LastUpdate = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                if (LastUpdate["port"]?.GetValue<int>() is < 1 or > 65535)
                {
                    return Json(HttpStatusCode.BadRequest, new JsonObject
                    {
                        ["success"] = false,
                        ["message"] = "Validation failed: The field Port must be between 1 and 65535."
                    });
                }

                foreach (var (name, value) in LastUpdate.Where(field => field.Key != "password")) Stored[name] = value?.DeepClone();
                return Data(Stored);
            }

            if (path.EndsWith(ConnectionId, StringComparison.Ordinal) && !DetailUnavailable) return Data(Stored);
            return path.EndsWith("/connections", StringComparison.Ordinal)
                ? Data(new JsonArray(Stored.DeepClone()))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Data(JsonNode data) =>
            Json(HttpStatusCode.OK, new JsonObject { ["success"] = true, ["data"] = data.DeepClone() });

        private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) => new(status)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
    }
}
