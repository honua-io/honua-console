using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

public sealed class PageWriteGuardTests
{
    private static readonly IReadOnlySet<string> Found = PageWriteInventory.Read().Select(write => write.ToString()).ToHashSet();
    private static readonly string[] Covered = [.. StoredDocumentEditors.All.SelectMany(editor => editor.Covers).Select(write => write.ToString())];
    private static readonly string[] Exempt = [.. PageWriteExemptions.ByReason.Values.SelectMany(writes => writes)];

    [Fact]
    public void EveryPageThatWrites_HasARoundTripOrAReasonForNone()
    {
        var unexplained = Found.Except(Covered).Except(Exempt).Order();

        Assert.True(!unexplained.Any(), $"Add a row to the table of editors, or a reason to {nameof(PageWriteExemptions)}, for:\n{string.Join("\n", unexplained)}");
    }

    [Fact]
    public void TableAndExemptions_NameOnlyWritesThatExist() =>
        Assert.Empty(Covered.Concat(Exempt).Except(Found));

    [Fact]
    public void AWriteIsCoveredOrExempt_NotBoth() =>
        Assert.Empty(Covered.Intersect(Exempt));

    [Fact]
    public void APageThatWritesWithoutAnInterface_IsFound() =>
        Assert.Contains(
            new PageWrite(nameof(PageWithItsOwnHttpClient), "HttpClientJsonExtensions.PutAsJsonAsync"),
            PageWriteInventory.Read(typeof(PageWithItsOwnHttpClient).Assembly));

    private sealed class PageWithItsOwnHttpClient : ComponentBase
    {
        [Inject]
        public HttpClient Http { get; set; } = null!;

        public Task SaveAsync() => Http.PutAsJsonAsync("items/1", "value");
    }
}
