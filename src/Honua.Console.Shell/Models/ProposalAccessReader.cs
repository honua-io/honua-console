using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// Finds the values that decide who can use the result, shallowest first, so embedded content never comes before the call's own values.
internal static partial class ProposalAccessReader
{
    public const int ValueLimit = 20;

    // A map style's layout visibility only turns drawing on and off, and feature attributes are data.
    private static readonly HashSet<string> ContentMembers = new(StringComparer.Ordinal) { "layout", "features" };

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
                return new(values);
            }

            foreach (var node in ShallowestFirst(root).Where(node => node.IsAccess && IsPlainValue(node.Value)))
            {
                if (values.Count == ValueLimit)
                {
                    return new(values);
                }

                values.Add(new(Shown(node.Path), Shown(Text(node.Value))));
            }

            return new(values) { IsComplete = !WithholdsArguments(root) };
        }
        catch (Exception exception) when (ProposalParameters.IsUnreadable(exception))
        {
            return new(values);
        }
    }

    // The server replaces the whole text when it holds something that looks like a credential.
    private static bool WithholdsArguments(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(ProposalParameters.ArgumentsMember, out var arguments)
        && arguments.ValueKind == JsonValueKind.String
        && ProposalJsonText.TryParse(arguments.GetString()!) is null;

    private static IEnumerable<Node> ShallowestFirst(JsonElement root)
    {
        var pending = new Queue<Node>([new(string.Empty, root)]);
        while (pending.TryDequeue(out var node))
        {
            yield return node;
            foreach (var child in Children(node))
            {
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
                .Where(property => !ContentMembers.Contains(property.Name))
                .Select(property => new Node(
                    ProposalParameters.Shorten(node.Path.Length == 0 ? property.Name : $"{node.Path}.{property.Name}"),
                    property.Value)
                {
                    IsAccess = node.IsAccess || AccessName().IsMatch(property.Name)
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

    private static bool IsPlainValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => false,
        JsonValueKind.Array => value.EnumerateArray().All(item => item.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)),
        _ => true,
    };

    private static string Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    private static string Shown(string text) => ProposalParameters.ShowInvisible(ProposalParameters.Shorten(text));

    [GeneratedRegex("visibility|anonymous|public(?!ation)|shar(e|ing)|role|access|audience", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccessName();
}
