using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

// The server fills in a stored MapLibre style when it sends it: full addresses, a font address and the zoom range it
// serves. The loaded copy can be incomplete.
public static class ServedStyle
{
    private static readonly string[] StyleAddresses = ["sprite", "glyphs"];
    private static readonly string[] SourceAddresses = ["url", "tiles"];
    private static readonly string[] SourceMembers = [.. SourceAddresses, "minzoom", "maxzoom"];
    private static readonly string[] PropertyGroups = ["paint", "layout"];

    public static IReadOnlyList<string> FindMissingParts(string servedJson, string storedJson)
    {
        if (Parse(servedJson) is not { } served || Parse(storedJson) is not { } stored)
        {
            return ["parts of a style that Console cannot read"];
        }

        var missing = MissingMembers(served, stored).Select(member => $"“{member}” of the style").ToList();
        foreach (var (name, storedSource) in Objects(stored["sources"]))
        {
            missing.AddRange((served["sources"] as JsonObject)?[name] is JsonObject servedSource
                ? MissingMembers(servedSource, storedSource).Select(member => $"“{member}” of the source “{name}”")
                : [$"the source “{name}”"]);
        }

        var servedLayers = Layers(served);
        foreach (var layer in Layers(stored))
        {
            missing.AddRange(servedLayers.FirstOrDefault(candidate => JsonNode.DeepEquals(candidate["id"], layer["id"])) is { } servedLayer
                ? FindMissingLayerParts(servedLayer, layer)
                : [$"the layer “{layer["id"]}”"]);
        }

        return missing;
    }

    public static bool IsSame(string first, string second) =>
        first == second || (Parse(first) is { } left && Parse(second) is { } right && JsonNode.DeepEquals(left, right));

    // False when the served style holds something else than the stored one, apart from what the server fills in.
    // A style that cannot be read counts as a copy, because FindMissingParts reports it.
    public static bool IsCopyOf(string servedJson, string storedJson) =>
        Parse(servedJson) is not { } served || Parse(storedJson) is not { } stored
        || (Holds(stored, served, [.. StyleAddresses, "version", "sources", "layers"])
            && Objects(served["sources"]).All(source =>
                (stored["sources"] as JsonObject)?[source.Key] is JsonObject storedSource && Holds(storedSource, source.Value, SourceMembers))
            && Layers(served).All(layer => Layers(stored).Any(candidate => IsCopyOfLayer(layer, candidate))));

    private static bool IsCopyOfLayer(JsonObject served, JsonObject stored) =>
        Holds(stored, served, PropertyGroups)
        && PropertyGroups.All(group => served[group] is not JsonObject properties
            || (stored[group] is JsonObject storedProperties && Holds(storedProperties, properties, [])));

    private static bool Holds(JsonObject stored, JsonObject served, string[] except) =>
        served.All(member => except.Contains(member.Key) || JsonNode.DeepEquals(member.Value, stored[member.Key]));

    public static string WithStoredAddresses(string submittedJson, string servedJson, string storedJson) =>
        Parse(submittedJson) is { } submitted && Parse(servedJson) is { } served && Parse(storedJson) is { } stored
            && RestoreAddresses(new(submitted, served, stored))
            ? Write(submitted)
            : submittedJson;

    // For a style that can only be read as it is served. An address on the server itself means the same without its host.
    public static string WithRelativeAddresses(string submittedJson, string servedJson, Uri serverBaseUri)
    {
        ArgumentNullException.ThrowIfNull(serverBaseUri);
        if (Parse(servedJson) is not { } served)
        {
            return submittedJson;
        }

        var stored = served.DeepClone().AsObject();
        var serverAddress = serverBaseUri.AbsoluteUri.TrimEnd('/');
        MakeRelative(stored, serverAddress);
        foreach (var (_, source) in Objects(stored["sources"]))
        {
            MakeRelative(source, serverAddress);
        }

        return WithStoredAddresses(submittedJson, servedJson, stored.ToJsonString());
    }

    private static void MakeRelative(JsonObject owner, string serverAddress)
    {
        foreach (var name in StyleAddresses.Concat(SourceAddresses).Where(owner.ContainsKey))
        {
            if (owner[name] is JsonArray addresses)
            {
                owner[name] = new JsonArray([.. addresses.Select(address => Relative(address, serverAddress))]);
            }
            else
            {
                owner[name] = Relative(owner[name], serverAddress);
            }
        }
    }

    private static JsonNode? Relative(JsonNode? address, string serverAddress) =>
        address is JsonValue value && value.TryGetValue<string>(out var text) && text.StartsWith(serverAddress + "/", StringComparison.OrdinalIgnoreCase)
            ? text[serverAddress.Length..]
            : address?.DeepClone();

    private sealed record Versions(JsonObject Submitted, JsonObject Served, JsonObject Stored);

    private static bool RestoreAddresses(Versions style)
    {
        var restored = Restore(StyleAddresses, style);
        foreach (var (name, source) in Objects(style.Submitted["sources"]))
        {
            restored |= (style.Served["sources"] as JsonObject)?[name] is JsonObject servedSource
                && (style.Stored["sources"] as JsonObject)?[name] is JsonObject storedSource
                && Restore(HasSameAddresses(source, servedSource) ? SourceMembers : SourceAddresses, new(source, servedSource, storedSource));
        }

        return restored;
    }

    // The zoom range belongs to the tiles: a source with other tiles keeps the range that was submitted with them.
    private static bool HasSameAddresses(JsonObject submitted, JsonObject served) =>
        SourceAddresses.All(member => JsonNode.DeepEquals(submitted[member], served[member]));

    private static bool Restore(string[] members, Versions versions)
    {
        var (submitted, served, stored) = versions;
        var filledIn = members
            .Where(member => JsonNode.DeepEquals(submitted[member], served[member]) && !JsonNode.DeepEquals(served[member], stored[member]))
            .ToArray();
        foreach (var member in filledIn)
        {
            if (stored.ContainsKey(member)) submitted[member] = stored[member]?.DeepClone();
            else submitted.Remove(member);
        }

        return filledIn.Length > 0;
    }

    private static IEnumerable<string> FindMissingLayerParts(JsonObject served, JsonObject stored) =>
        MissingMembers(served, stored)
            .Concat(PropertyGroups.SelectMany(group => served[group] is JsonObject servedGroup && stored[group] is JsonObject storedGroup
                ? MissingMembers(servedGroup, storedGroup)
                : []))
            .Select(member => $"“{member}” of the layer “{stored["id"]}”");

    private static IEnumerable<string> MissingMembers(JsonObject served, JsonObject stored) =>
        stored.Select(member => member.Key).Where(name => !served.ContainsKey(name));

    private static JsonObject[] Layers(JsonObject style) => (style["layers"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [style];

    private static KeyValuePair<string, JsonObject>[] Objects(JsonNode? owner) => owner is JsonObject members
        ? members.Where(member => member.Value is JsonObject).Select(member => KeyValuePair.Create(member.Key, member.Value!.AsObject())).ToArray()
        : [];

    private static string Write(JsonObject style) => style.ToJsonString(LayerStyleDrawingCodec.WriteOptions);

    private static JsonObject? Parse(string json)
    {
        try
        {
            // Cloning reads every member, so a name given twice shows here and not while two styles are compared.
            return JsonNode.Parse(json) is JsonObject style && JsonNode.DeepEquals(style, style.DeepClone()) ? style : null;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return null;
        }
    }
}
