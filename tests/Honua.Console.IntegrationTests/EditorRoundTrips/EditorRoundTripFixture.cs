using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EditorRoundTripCollection : ICollectionFixture<EditorRoundTripFixture>
{
    public const string Name = "EditorRoundTrip";
}

public sealed class EditorRoundTripFixture : HonuaServerFixtureBase
{
    public const string DatabaseSecret = "ConnectionStrings__DefaultConnection";

    private HttpClient? _http;
    private string? _databaseConnectionId;

    // The live job builds the reviewed honua-server revision for its license test. The older published image it also
    // runs has no routes for some of these editors.
    protected override LiveServerIntegrationOptions Configure(LiveServerIntegrationOptions options) => options with
    {
        ServerImage = Environment.GetEnvironmentVariable("HONUA_CONSOLE_LICENSE_CANDIDATE_IMAGE") ?? options.ServerImage,
        ServerEnvironment = string.Join(';',
            options.ServerEnvironment,
            "Licensing__Mode=Disabled",
            "Alerts__Enabled=true",
            "Capabilities__Experimental__alerts.geofence__Enabled=true",
            "Alerts__Dispatch__Email__SmtpHost=mail.example",
            "Alerts__Dispatch__Email__FromAddress=alerts@example.org",
            "Alerts__Dispatch__Email__DefaultRecipient=operator@example.org",
            "Alerts__Dispatch__AwsSns__TopicArn=arn:aws:sns:us-east-1:000000000000:alerts",
            $"Security__RequestSecretReferences__AllowedEnvironmentVariables__0={DatabaseSecret}")
    };

    protected override string? ExternalBaseUriSkipReason =>
        "The editor round trips seed PostGIS tables directly and require the Testcontainers PostGIS; "
        + "set HONUA_CONSOLE_SERVER_IMAGE instead of HONUA_CONSOLE_EXTERNAL_BASE_URL.";

    // The layer lists ask once for every connection and service, so the seeded layers share one connection.
    public async Task<string> UseDatabaseConnectionAsync() => _databaseConnectionId ??=
        (string)(await SendAsync(HttpMethod.Post, "/api/v1/admin/connections/", JsonNode.Parse("""
            {"name":"Round trip","host":"postgres","port":5432,"databaseName":"honua","username":"honua","password":"honua",
             "provider":"postgis","sslRequired":false,"sslMode":"Disable"}
            """)))["connectionId"]!;

    public Task<JsonNode> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    public async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonNode? body = null)
    {
        var (status, answer) = await TrySendAsync(method, path, body);
        Assert.True(status is >= 200 and < 300, $"{method} {path} answered {status}: {answer?.ToJsonString()}");
        return answer is JsonObject envelope && envelope.ContainsKey("success") && envelope["data"] is { } data
            ? data.DeepClone()
            : answer ?? new JsonObject();
    }

    public async Task<(int Status, JsonNode? Answer)> TrySendAsync(HttpMethod method, string path, JsonNode? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Content = body is null ? null : JsonContent.Create(body);
        return await TrySendAsync(request);
    }

    public async Task<(int Status, JsonNode? Answer)> TrySendAsync(HttpRequestMessage request)
    {
        _http ??= CreateLoopbackClient();
        request.Headers.TryAddWithoutValidation("X-API-Key", Options.StudioAdminApiKey);
        using var response = await _http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    public async Task<JsonObject> ReadStoredMetadataAsync()
    {
        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT s.document::text FROM honua.metadata_v2_snapshots s JOIN honua.metadata_v2_current c USING (environment, revision)",
            connection);
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync())!)!.AsObject();
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
