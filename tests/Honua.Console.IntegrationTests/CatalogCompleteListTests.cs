using System.Net;
using System.Net.Http.Json;
using System.Web;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class CatalogCompleteListTests
{
    [Fact]
    public void EveryCatalogItemCanBeReached()
    {
        using var view = new CatalogView(Items(60));

        Assert.Equal("60", view.Page.Find(".console-metric-value").TextContent);
        Assert.Equal(25, view.Titles.Count);

        view.Page.Find("[data-list-pager] button[aria-label='Last page']").Click();

        Assert.Equal(10, view.Titles.Count);
        Assert.Contains("Results 51 to 60 (out of 60 items)", view.Page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsBeyondTheFirstServerPageAreIncluded()
    {
        using var view = new CatalogView(Items(450));

        Assert.Equal("450", view.Page.Find(".console-metric-value").TextContent);
        Assert.Empty(view.Page.FindAll("[data-catalog-truncated]"));
        Assert.Equal("450", view.TypeCount("Datasets"));
    }

    [Fact]
    public void AnIncompleteReadIsStated()
    {
        using var view = new CatalogView(Items(2300));

        Assert.Contains("first 2,000 of 2,300", view.Page.Find("[data-catalog-truncated]").TextContent, StringComparison.Ordinal);
        Assert.Equal("2000+", view.TypeCount("Datasets"));
    }

    [Theory]
    [InlineData("catalog?tag=absent")]
    [InlineData("catalog?type=map&tag=absent")]
    public void AnIncompleteReadDoesNotClaimThatNothingMatches(string address)
    {
        var items = Enumerable.Range(1, 2300).Select(id => Item(id, $"Item {id}", type: "map")).ToArray();
        using var view = new CatalogView(items, address: address);

        Assert.Contains("items that were read", view.Page.Find("[data-catalog-filtered-empty]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedLaterPageIsAFailedRead()
    {
        using var view = new CatalogView(Items(450), failAfterFirstPage: true);

        Assert.Contains("Catalog could not load", view.Page.Markup, StringComparison.Ordinal);
        Assert.Empty(view.Titles);
    }

    [Fact]
    public void TheTagFilterKeepsOnlyTaggedItems()
    {
        using var view = new CatalogView([Item(1, "Roads", tags: ["transport"]), Item(2, "Parcels", tags: ["land"]), Item(3, "Bridges", tags: ["Transport", "land"])]);

        view.Page.Find("[data-catalog-filter='tag']").Input("transport");

        view.Page.WaitForAssertion(() => Assert.Equal(["Bridges", "Roads"], view.Titles.Order()));
    }

    [Theory]
    [InlineData("title-asc", "Alpha,Bravo,Charlie,Delta")]
    [InlineData("title-desc", "Delta,Charlie,Bravo,Alpha")]
    [InlineData("modified-desc", "Charlie,Alpha,Bravo,Delta")]
    [InlineData("modified-asc", "Delta,Bravo,Alpha,Charlie")]
    public void TheSortControlOrdersTheItems(string sort, string expected)
    {
        using var view = new CatalogView([Item(2, "Bravo", day: 2), Item(4, "Delta", day: null), Item(3, "Charlie", day: 9), Item(1, "Alpha", day: 5)]);

        view.Page.Find("[data-catalog-filter='sort']").Change(sort);

        view.Page.WaitForAssertion(() => Assert.Equal(expected.Split(','), view.Titles));
    }

    [Fact]
    public void AnUndatedItemDoesNotShowTodaysDate()
    {
        using var view = new CatalogView([Item(1, "Undated", day: null)]);

        Assert.Equal("—", view.Page.Find("tbody td[data-catalog-modified]").TextContent.Trim());
    }

    [Fact]
    public void ChangingAFilterReturnsToTheFirstPage()
    {
        using var view = new CatalogView(Items(60));
        view.Page.Find("[data-list-pager] button[aria-label='Last page']").Click();

        view.Page.Find("[data-catalog-filter='sort']").Change("title-desc");

        view.Page.WaitForAssertion(() => Assert.Equal("Item 0060", view.Titles[0]));
    }

    [Fact]
    public void AVisibilityTheServerCannotFilterIsRefused()
    {
        using var view = new CatalogView(Items(3));

        view.Page.Find("[data-catalog-filter='visibility']").Change("public-link");

        view.Page.WaitForAssertion(() => Assert.Contains("does not support filtering", view.Page.Markup, StringComparison.Ordinal));
        Assert.Empty(view.Titles);
    }

    [Fact]
    public void ACursorInTheAddressDoesNotHideItems()
    {
        using var view = new CatalogView(Items(60), address: "catalog?cursor=50");

        Assert.Equal("60", view.Page.Find(".console-metric-value").TextContent);
    }

    [Fact]
    public void TypeCountsThatWereNotReadAreNotShownAsZero()
    {
        using var view = new CatalogView([Item(1, "Roads"), Item(2, "Base map", type: "map")]);
        Assert.Equal("1", view.TypeCount("Maps"));

        view.Page.Find("[data-catalog-filter='type']").Change("dataset");

        view.Page.WaitForAssertion(() => Assert.Equal(["Roads"], view.Titles));
        Assert.Equal("1", view.TypeCount("Datasets"));
        Assert.Null(view.TypeCount("Maps"));
        Assert.Null(view.TypeCount("All"));
    }

    private static HonuaConsoleContentItem[] Items(int count) =>
        Enumerable.Range(1, count).Select(index => Item(index, $"Item {index:0000}")).ToArray();

    private static HonuaConsoleContentItem Item(int id, string title, string type = "dataset", int? day = 1, string[]? tags = null) => new()
    {
        Id = $"item-{id:0000}",
        Name = $"item-{id:0000}",
        Title = title,
        ItemType = type,
        Visibility = "organization",
        OwnerId = "owner-1",
        Actions = ["view"],
        Tags = tags ?? [],
        UpdatedAt = day is { } value ? new DateTimeOffset(2026, 5, value, 8, 0, 0, TimeSpan.Zero) : null,
    };

    private sealed class CatalogView : IDisposable
    {
        private readonly BunitContext _context = new();

        public CatalogView(IReadOnlyList<HonuaConsoleContentItem> items, bool failAfterFirstPage = false, string address = "catalog")
        {
            var baseUri = new Uri("https://honua.test");
            var http = new HttpClient(new ContentServer(items, failAfterFirstPage)) { BaseAddress = baseUri };
            _context.JSInterop.Mode = JSRuntimeMode.Loose;
            _context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
            _context.Services.AddSingleton<IConsoleCatalogClient>(new HonuaServerConsoleCatalogClient(
                new HonuaConsoleContentHttpClient(http, new HonuaConsoleContentClientOptions(baseUri))));
            _context.Services.AddSingleton<IConsoleCatalogReadContextResolver>(new SignedIn());
            _context.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());
            _context.Services.GetRequiredService<NavigationManager>().NavigateTo(address);
            Page = _context.Render<CatalogPage>();
            Page.WaitForState(() => !Page.Markup.Contains("Loading catalog", StringComparison.Ordinal), TimeSpan.FromSeconds(10));
        }

        public IRenderedComponent<CatalogPage> Page { get; }

        public IReadOnlyList<string> Titles =>
            Page.FindAll("tbody th a").Select(link => link.ChildNodes[^1].TextContent.Trim()).ToArray();

        public string? TypeCount(string label) =>
            Page.FindAll("nav.console-type-strip a")
                .Single(link => link.QuerySelectorAll("span").Any(span => span.TextContent == label))
                .QuerySelector("small")?.TextContent;

        public void Dispose() => _context.Dispose();
    }

    private sealed class SignedIn : IConsoleCatalogReadContextResolver
    {
        public Task<CatalogReadContext> ResolveAsync(string? publicLinkToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(CatalogReadContext.Authenticated);
    }

    private sealed class ContentServer(IReadOnlyList<HonuaConsoleContentItem> items, bool failAfterFirstPage) : HttpMessageHandler
    {
        private const int LargestPage = 200;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var offset = int.Parse(query["cursor"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            if (failAfterFirstPage && offset > 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            var limit = Math.Min(int.Parse(query["limit"] ?? "25", System.Globalization.CultureInfo.InvariantCulture), LargestPage);
            var matching = items.Where(item => query["itemType"] is not { } type || item.ItemType == type).ToArray();
            var end = Math.Min(offset + limit, matching.Length);
            var data = new HonuaConsoleContentListResponse
            {
                Items = matching[offset..end],
                Total = matching.Length,
                NextCursor = end < matching.Length ? end.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { success = true, data }) });
        }
    }
}
