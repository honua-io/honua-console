using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public static class ReadPolicyRules
{
    private const string CheckEveryRole =
        "The effect depends on the roles each caller has and on the services the layer is published in. Check the result for each role that reads the layer.";

    public const string Rows =
        "A row policy limits the callers who have the role it names, and every caller when it is for all roles. Adding or deleting a policy can give some callers rows they could not read before, and take rows from others. " + CheckEveryRole;

    public const string Fields =
        "A field mask can hide a field from callers who have the role it names. Adding or deleting a mask can show fields to some callers and hide them from others. " + CheckEveryRole;

    public static string Adding(CreateAdminRlsPolicyRequest request, IEnumerable<ReadPolicyLabel> others)
    {
        ArgumentNullException.ThrowIfNull(request);
        return $"""
            Attribute / column: {request.Attribute}
            Identity claim type: {request.ClaimType}
            Comparison: {request.Comparison}
            Additional filter expression: {request.FilterExpression ?? "none"}
            Area geometry: {request.AreaGeometry ?? "none"}
            Description: {request.Description ?? "none"}

            {ChangingRows(request.Layer, others)}
            """;
    }

    public static string Adding(CreateAdminFieldMaskPolicyRequest request, IEnumerable<ReadPolicyLabel> others)
    {
        ArgumentNullException.ThrowIfNull(request);
        return $"Description: {request.Description ?? "none"}\n\n{ChangingFields(request.Layer, others)}";
    }

    public static string ChangingRows(string layer, IEnumerable<ReadPolicyLabel> others) =>
        $"{Rows}\n\nOther row policies that can apply to the same layers: {SharingLayers(layer, others)}.";

    public static string ChangingFields(string layer, IEnumerable<ReadPolicyLabel> others) =>
        $"{Fields}\n\nOther field masks that can apply to the same layers: {SharingLayers(layer, others)}.";

    private static string SharingLayers(string layer, IEnumerable<ReadPolicyLabel> others)
    {
        var shared = others.Where(other => CanShareLayer(layer, other.Layer)).Select(other => other.Text).ToArray();
        return shared.Length == 0 ? "none" : string.Join("; ", shared);
    }

    // The service is not compared: a layer can be published in several services.
    private static bool CanShareLayer(string left, string right) =>
        left.Trim() == "*" || right.Trim() == "*" || string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}

public sealed record ReadPolicyLabel(string Layer, string Text)
{
    public static ReadPolicyLabel Of(AdminRlsPolicyResponse policy) =>
        new(policy.Layer, $"{policy.Role} on {policy.Service}/{policy.Layer} ({policy.Attribute})");

    public static ReadPolicyLabel Of(AdminFieldMaskPolicyResponse policy) =>
        new(policy.Layer, $"{policy.Role} on {policy.Service}/{policy.Layer} ({policy.Attribute})");
}
