using System.Text.Json.Nodes;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed record JsonDifference(string Path, string Before, string After)
{
    private const string Absent = "(absent)";

    public bool IsRemoval => After is Absent or "null";

    public override string ToString() => $"{Path}: {Before} -> {After}";

    public static IReadOnlyList<JsonDifference> Between(JsonNode? before, JsonNode? after) => [.. Compare("$", before, after)];

    private static IEnumerable<JsonDifference> Compare(string path, JsonNode? before, JsonNode? after) => (before, after) switch
    {
        (JsonObject left, JsonObject right) => left.Select(member => member.Key).Union(right.Select(member => member.Key))
            .SelectMany(name => CompareMember($"{path}.{name}", (left, right), name)),
        (JsonArray left, JsonArray right) when !IsListOfPlainValues(left, right) => Enumerable.Range(0, Math.Max(left.Count, right.Count))
            .SelectMany(index => CompareItem($"{path}[{index}]", (left, right), index)),
        _ => JsonNode.DeepEquals(before, after) ? [] : [new JsonDifference(path, Text(before), Text(after))]
    };

    private static IEnumerable<JsonDifference> CompareMember(string path, (JsonObject Before, JsonObject After) parents, string name) =>
        (parents.Before.ContainsKey(name), parents.After.ContainsKey(name)) switch
        {
            (true, true) => Compare(path, parents.Before[name], parents.After[name]),
            (true, false) => [new JsonDifference(path, Text(parents.Before[name]), Absent)],
            _ => [new JsonDifference(path, Absent, Text(parents.After[name]))]
        };

    private static IEnumerable<JsonDifference> CompareItem(string path, (JsonArray Before, JsonArray After) parents, int index) =>
        index >= parents.After.Count ? [new JsonDifference(path, Text(parents.Before[index]), Absent)]
        : index >= parents.Before.Count ? [new JsonDifference(path, Absent, Text(parents.After[index]))]
        : Compare(path, parents.Before[index], parents.After[index]);

    // A removed entry of a plain list moves every entry after it, so such a list is one value.
    private static bool IsListOfPlainValues(JsonArray left, JsonArray right) => left.Concat(right).All(item => item is JsonValue);

    private static string Text(JsonNode? node) => node?.ToJsonString() ?? "null";
}
