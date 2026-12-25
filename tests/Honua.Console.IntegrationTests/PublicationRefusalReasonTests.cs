using System.Net;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

public sealed class PublicationRefusalReasonTests
{
    private const string ServerReason = "The server says why.";

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ARefusal_CarriesTheServersReason(HttpStatusCode status) =>
        Assert.Equal(ServerReason, await RefuseAsync(status, new { title = "Refused", detail = ServerReason }));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "admin authentication is missing")]
    [InlineData(HttpStatusCode.Forbidden, "lacks admin permission")]
    [InlineData(HttpStatusCode.TooManyRequests, "Too many requests")]
    public async Task SignInPermissionAndRetryTexts_Stay(HttpStatusCode status, string expected) =>
        Assert.Contains(expected, await RefuseAsync(status, new { title = "Refused", detail = ServerReason }), StringComparison.Ordinal);

    [Fact]
    public async Task AnAnswerWithOnlyTheStatusPhrase_KeepsTheConsolesText() =>
        Assert.Equal("This server version does not offer this feature.", await RefuseAsync(HttpStatusCode.NotFound, new { title = "Not Found" }));

    private static async Task<string> RefuseAsync(HttpStatusCode status, object body)
    {
        var baseUri = new Uri("https://honua.test");
        using var server = new FakePublicationServer { ChangeAnswer = () => FakePublicationServer.Json(body, status) };
        using var client = new HonuaContentPublicationHttpClient(new HttpClient(server) { BaseAddress = baseUri }, new(baseUri));
        return (await client.RollbackAsync(FakePublicationServer.PublicationId, new() { TargetVersionId = "ver-1" })).Issue!.Detail;
    }
}
