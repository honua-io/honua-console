using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// Finds the values that decide who can use the result, shallowest first, so embedded content never comes before the call's own values.
internal static partial class ProposalAccessReader
{
    public const int ValueLimit = 20;

    // Bounds the time a very large payload takes to open.
    private const int NodeLimit = 3_000;

    private const string Redacted = "[REDACTED]";

    private sealed record Node(string Path, JsonElement Value)
    {
        public bool IsAccess { get; init; }
    }

    public static ProposalAccessValues Read(string received)
    {
        var values = new List<ProposalAccessValue>();
        try
        {
            if (ProposalJsonText.TryParse(received) is not { } root)
            {
                return new(values, ProposalAccessCoverage.Partial);
            }

            var visited = 0;
            foreach (var node in ShallowestFirst(root))
            {
                if (visited++ == NodeLimit || values.Count > ValueLimit)
                {
                    break;
                }

                if (node.IsAccess && IsPlainValue(node.Value))
                {
                    values.Add(new(Shown(node.Path), Shown(Text(node.Value))));
                }
            }

            var isPartial = visited > NodeLimit || values.Count > ValueLimit;
            return new(values.Take(ValueLimit).ToArray(), isPartial ? ProposalAccessCoverage.Partial : ArgumentsCoverage(root));
        }
        catch (Exception exception) when (ProposalParameters.IsUnreadable(exception))
        {
            return new(values, ProposalAccessCoverage.Partial);
        }
    }

    // The server replaces the whole text when it holds something that looks like a credential.
    private static ProposalAccessCoverage ArgumentsCoverage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return ProposalAccessCoverage.Listed;
        }

        if (HasRedactedBody(root))
        {
            return ProposalAccessCoverage.ArgumentsWithheld;
        }

        if (!root.TryGetProperty(ProposalParameters.ArgumentsMember, out var arguments)
            || arguments.ValueKind != JsonValueKind.String)
        {
            return ProposalAccessCoverage.Listed;
        }

        var text = arguments.GetString()!;
        if (text == Redacted)
        {
            return ProposalAccessCoverage.ArgumentsWithheld;
        }

        return ProposalJsonText.TryParse(text) is null ? ProposalAccessCoverage.Partial : ProposalAccessCoverage.Listed;
    }

    private static bool HasRedactedBody(JsonElement root) =>
        root.TryGetProperty("parameters", out var parameters)
        && parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty("body", out var body)
        && body.ValueKind == JsonValueKind.String
        && body.GetString() == Redacted;

    private static IEnumerable<Node> ShallowestFirst(JsonElement root)
    {
        var pending = new Queue<Node>([new(string.Empty, root)]);
        while (pending.TryDequeue(out var node))
        {
            foreach (var child in Children(node).Where(child => child.IsAccess || HoldsValues(child.Value)))
            {
                yield return child;
                pending.Enqueue(child);
            }
        }
    }

    private static IEnumerable<Node> Children(Node node)
    {
        var value = node.Value.ValueKind == JsonValueKind.String
            ? ProposalJsonText.TryParse(node.Value.GetString()!) ?? node.Value
            : node.Value;
        return value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject()
                .Where(property => !IsFeatureList(property))
                .Select(property => new Node(
                    ProposalParameters.Shorten(node.Path.Length == 0 ? property.Name : $"{node.Path}.{property.Name}"),
                    property.Value)
                {
                    IsAccess = !IsDrawingSwitch(property) && (node.IsAccess || AccessName().IsMatch(property.Name))
                }),
            JsonValueKind.Array when !IsPlainValue(value) => value.EnumerateArray()
                .Select((item, index) => new Node(
                    string.Create(CultureInfo.InvariantCulture, $"{node.Path}[{index}]"), item)
                {
                    IsAccess = node.IsAccess
                }),
            _ => [],
        };
    }

    // Feature attributes are data, whatever their names.
    private static bool IsFeatureList(JsonProperty property) =>
        property.Value.ValueKind == JsonValueKind.Array && property.NameEquals("features");

    // A map style turns the drawing of a layer on and off with these values; no access setting uses them.
    private static bool IsDrawingSwitch(JsonProperty property) =>
        property.NameEquals("visibility")
        && property.Value.ValueKind == JsonValueKind.String
        && (property.Value.ValueEquals("visible") || property.Value.ValueEquals("none"));

    private static bool HoldsValues(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object or JsonValueKind.Array => !IsPlainValue(value),
        JsonValueKind.String => ProposalJsonText.StartsAsJson(value.GetString()!),
        _ => false,
    };

    // An empty object or a list of single values reads well on one line.
    private static bool IsPlainValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => !value.EnumerateObject().Any(),
        JsonValueKind.Array => value.EnumerateArray().All(item =>
            item.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array) && !HoldsValues(item)),
        _ => true,
    };

    private static string Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    private static string Shown(string text) => ProposalParameters.ShowInvisible(ProposalParameters.Shorten(text));

    [GeneratedRegex("visibility|anonymous|public(?!ation)|shar(e|ing)|role|access|audience|permission|scope|grant", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccessName();
}
