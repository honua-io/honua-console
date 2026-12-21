using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public readonly record struct HonuaAdminCatalogQuery(int Page, int PageSize, string? NameQuery)
{
    // SHIM(honua-sdk-dotnet#166): The published Admin catalog query has no paired physical-layer scope.
    public Guid? ConnectionId { get; init; }

    public int? StorageLayerId { get; init; }

    public string? FolderId { get; init; }

    public const int MaxPageSize = 100;

    public static HonuaAdminCatalogQuery First { get; } = new(1, MaxPageSize, null);

    public HonuaAdminCatalogQuery Next() => this with { Page = Page + 1 };

    public string AppendTo(string path, string? serviceName = null)
    {
        var parts = new List<string>
        {
            "page=" + Page.ToString(CultureInfo.InvariantCulture),
            "pageSize=" + PageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (ConnectionId is { } connectionId && StorageLayerId is { } layerId)
        {
            parts.Add("connectionId=" + connectionId.ToString("D"));
            parts.Add("storageLayerId=" + layerId.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(FolderId))
        {
            parts.Add("folderId=" + Uri.EscapeDataString(FolderId));
        }

        if (!string.IsNullOrWhiteSpace(serviceName))
        {
            parts.Add("serviceName=" + Uri.EscapeDataString(serviceName));
        }

        if (!string.IsNullOrWhiteSpace(NameQuery))
        {
            parts.Add("q=" + Uri.EscapeDataString(NameQuery.Trim()));
        }

        return path + "?" + string.Join('&', parts);
    }
}

public readonly record struct HonuaAdminLayerListRequest(string? ServiceName, HonuaAdminCatalogQuery Page);

[JsonConverter(typeof(HonuaAdminCatalogPageConverter))]
public sealed record HonuaAdminServicePage
{
    public Honua.Sdk.Admin.Models.ServiceSummary[] Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }

    public int LayerTotal { get; init; }
}

// SHIM: the published ServiceSummary drops the service's own connectionId.
public static class HonuaAdminServiceConnection
{
    private static readonly ConditionalWeakTable<Honua.Sdk.Admin.Models.ServiceSummary, string> Connections = new();

    public static string? Of(Honua.Sdk.Admin.Models.ServiceSummary service) =>
        Connections.TryGetValue(service, out var connectionId) ? connectionId : null;

    internal static void Attach(Honua.Sdk.Admin.Models.ServiceSummary service, string? connectionId)
    {
        if (!string.IsNullOrWhiteSpace(connectionId)) Connections.AddOrUpdate(service, connectionId);
    }
}

[JsonConverter(typeof(HonuaAdminCatalogPageConverter))]
public sealed record HonuaAdminLayerPage
{
    public HonuaAdminPublishedLayerSummary[] Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int Total { get; init; }
}

public static class HonuaAdminCatalogReader
{
    public static bool IsValidPage<TPage>(TPage page, HonuaAdminCatalogQuery query) => page switch
    {
        HonuaAdminServicePage services => Valid(new() { Page = services.Page, PageSize = services.PageSize, Total = services.Total, Count = services.Items?.Length }, query),
        HonuaAdminLayerPage layers => Valid(new() { Page = layers.Page, PageSize = layers.PageSize, Total = layers.Total, Count = layers.Items?.Length }, query),
        _ => false
    };

    private readonly record struct PageShape
    {
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int Total { get; init; }
        public int? Count { get; init; }
    }

    private static bool Valid(PageShape page, HonuaAdminCatalogQuery query) =>
        page.Page == query.Page && page.Total >= 0 && page.Count is >= 0 && page.Count <= page.Total
        && (page.Total == 0 ? page.Count == 0 && page.PageSize >= 0 : page.PageSize > 0 && page.Count > 0 && page.Count <= page.PageSize);

    public static async Task<HonuaAdminEndpointResult<IReadOnlyList<TItem>>> ReadAllAsync<TPage, TItem>(
        Func<HonuaAdminCatalogQuery, CancellationToken, Task<HonuaAdminEndpointResult<TPage>>> read,
        Func<TPage, IReadOnlyList<TItem>?> items,
        Func<TPage, int> total,
        CancellationToken cancellationToken)
    {
        var collected = new List<TItem>();
        var query = HonuaAdminCatalogQuery.First;
        while (true)
        {
            var result = await read(query, cancellationToken).ConfigureAwait(false);
            if (result.Issue is { } issue)
            {
                return HonuaAdminEndpointResult<IReadOnlyList<TItem>>.FromIssue(issue);
            }

            if (result.Data is null || !IsValidPage(result.Data, query))
            {
                return HonuaAdminEndpointResult<IReadOnlyList<TItem>>.FromIssue(new HonuaAdminEndpointIssue(
                    "Unavailable",
                    "catalog-page",
                    "The server did not return a valid catalog page."));
            }

            var pageItems = items(result.Data) ?? [];
            var matchTotal = total(result.Data);
            if ((long)collected.Count + pageItems.Count > matchTotal)
                return HonuaAdminEndpointResult<IReadOnlyList<TItem>>.FromIssue(new HonuaAdminEndpointIssue(
                    "Unavailable", "catalog-page", "The catalog total changed during the read."));
            collected.AddRange(pageItems);
            if (collected.Count == matchTotal)
            {
                return HonuaAdminEndpointResult<IReadOnlyList<TItem>>.FromData(collected);
            }

            query = query.Next();
        }
    }
}

public sealed class HonuaAdminCatalogPageConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert == typeof(HonuaAdminServicePage) || typeToConvert == typeof(HonuaAdminLayerPage);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        if (typeToConvert == typeof(HonuaAdminServicePage))
        {
            return new ServiceConverter();
        }

        if (typeToConvert == typeof(HonuaAdminLayerPage))
        {
            return new LayerConverter();
        }

        throw new NotSupportedException(typeToConvert.FullName);
    }

    private static HonuaAdminServicePage ReadServicePage(JsonElement body, JsonSerializerOptions options)
    {
        var page = Read<HonuaAdminServicePage, Honua.Sdk.Admin.Models.ServiceSummary>(
            body,
            options,
            CompleteServices,
            (items, element) => ServicePage(items, element, options));
        var rows = body.ValueKind == JsonValueKind.Array ? body : Property(body, "Items", options);
        if (rows is { ValueKind: JsonValueKind.Array } listed)
        {
            foreach (var (service, row) in page.Items.Zip(listed.EnumerateArray()))
            {
                if (row.ValueKind == JsonValueKind.Object
                    && Property(row, "ConnectionId", options) is { ValueKind: JsonValueKind.String } connectionId)
                {
                    HonuaAdminServiceConnection.Attach(service, connectionId.GetString());
                }
            }
        }

        return page;
    }

    private static HonuaAdminLayerPage ReadLayerPage(JsonElement body, JsonSerializerOptions options) =>
        Read<HonuaAdminLayerPage, HonuaAdminPublishedLayerSummary>(
            body,
            options,
            CompleteLayers,
            (items, element) => LayerPage(items, element, options));

    private static void WriteServicePage(Utf8JsonWriter writer, HonuaAdminServicePage page, JsonSerializerOptions options) =>
        new CatalogWriter(writer, options).Write(page.Items, new PageNumbers(page.Page, page.PageSize, page.Total, page.LayerTotal));

    private static void WriteLayerPage(Utf8JsonWriter writer, HonuaAdminLayerPage page, JsonSerializerOptions options) =>
        new CatalogWriter(writer, options).Write(page.Items, new PageNumbers(page.Page, page.PageSize, page.Total, null));

    private static TPage Read<TPage, TItem>(
        JsonElement body,
        JsonSerializerOptions options,
        Func<TItem[], TPage> completeList,
        Func<TItem[], JsonElement, TPage> page)
        where TItem : class
    {
        if (body.ValueKind == JsonValueKind.Array)
        {
            return completeList(Items<TItem>(body, options));
        }

        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("An admin catalog page is an object or a list.");
        }

        var listed = Property(body, "Items", options);
        var items = listed is null ? [] : Items<TItem>(listed.Value, options);
        return page(items, body);
    }

    private static HonuaAdminServicePage CompleteServices(Honua.Sdk.Admin.Models.ServiceSummary[] items) => new()
    {
        Items = items,
        Page = 1,
        PageSize = items.Length,
        Total = items.Length,
        LayerTotal = LayerTotal(items)
    };

    private static int LayerTotal(Honua.Sdk.Admin.Models.ServiceSummary[] items)
    {
        var total = items.Sum(static service => (long)service.LayerCount);
        if (total is < int.MinValue or > int.MaxValue)
        {
            throw new JsonException("An admin catalog layer total is out of range.");
        }

        return (int)total;
    }

    private static HonuaAdminServicePage ServicePage(
        Honua.Sdk.Admin.Models.ServiceSummary[] items,
        JsonElement body,
        JsonSerializerOptions options) => new()
        {
            Items = items,
            Page = Number(body, "Page", options),
            PageSize = Number(body, "PageSize", options),
            Total = Number(body, "Total", options),
            LayerTotal = Number(body, "LayerTotal", options)
        };

    private static HonuaAdminLayerPage CompleteLayers(HonuaAdminPublishedLayerSummary[] items) => new()
    {
        Items = items,
        Page = 1,
        PageSize = items.Length,
        Total = items.Length
    };

    private static HonuaAdminLayerPage LayerPage(
        HonuaAdminPublishedLayerSummary[] items,
        JsonElement body,
        JsonSerializerOptions options) => new()
        {
            Items = items,
            Page = Number(body, "Page", options),
            PageSize = Number(body, "PageSize", options),
            Total = Number(body, "Total", options)
        };

    private readonly record struct PageNumbers(int Page, int PageSize, int Total, int? LayerTotal);

    private readonly record struct CatalogWriter(Utf8JsonWriter Json, JsonSerializerOptions Options)
    {
        public void Write<TItem>(TItem[] items, PageNumbers numbers)
        {
            Json.WriteStartObject();
            Json.WritePropertyName(Name(Options, "Items"));
            JsonSerializer.Serialize(Json, items, Options);
            WriteNumber("Page", numbers.Page);
            WriteNumber("PageSize", numbers.PageSize);
            WriteNumber("Total", numbers.Total);
            if (numbers.LayerTotal is { } layerTotal)
            {
                WriteNumber("LayerTotal", layerTotal);
            }

            Json.WriteEndObject();
        }

        private void WriteNumber(string propertyName, int value)
        {
            Json.WritePropertyName(Name(Options, propertyName));
            JsonSerializer.Serialize(Json, value, Options);
        }
    }

    private static string Name(JsonSerializerOptions options, string propertyName) =>
        options.PropertyNamingPolicy?.ConvertName(propertyName) ?? propertyName;

    private static TItem[] Items<TItem>(JsonElement body, JsonSerializerOptions options)
        where TItem : class
    {
        if (body.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return [];
        }

        if (body.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("An admin catalog list is an array.");
        }

        var items = body.Deserialize<TItem[]>(options) ?? [];
        foreach (var item in items)
        {
            if (item is null)
            {
                throw new JsonException("An admin catalog list entry is missing.");
            }
        }

        return items;
    }

    private static int Number(JsonElement body, string name, JsonSerializerOptions options)
    {
        if (Property(body, name, options) is not { } value)
        {
            return 0;
        }

        return value.Deserialize<int>(options);
    }

    private static JsonElement? Property(JsonElement body, string name, JsonSerializerOptions options)
    {
        var jsonName = Name(options, name);
        var comparison = options.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        JsonElement? match = null;
        foreach (var property in body.EnumerateObject())
        {
            if (property.Name.Equals(jsonName, comparison))
            {
                match = property.Value;
            }
        }

        return match;
    }

    private static TPage ReadDocument<TPage>(ref Utf8JsonReader reader, Func<JsonElement, TPage> read)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return read(document.RootElement);
    }

    private sealed class ServiceConverter : JsonConverter<HonuaAdminServicePage>
    {
        public override HonuaAdminServicePage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ReadDocument(ref reader, body => ReadServicePage(body, options));

        public override void Write(Utf8JsonWriter writer, HonuaAdminServicePage value, JsonSerializerOptions options) =>
            WriteServicePage(writer, value, options);
    }

    private sealed class LayerConverter : JsonConverter<HonuaAdminLayerPage>
    {
        public override HonuaAdminLayerPage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ReadDocument(ref reader, body => ReadLayerPage(body, options));

        public override void Write(Utf8JsonWriter writer, HonuaAdminLayerPage value, JsonSerializerOptions options) =>
            WriteLayerPage(writer, value, options);
    }
}
