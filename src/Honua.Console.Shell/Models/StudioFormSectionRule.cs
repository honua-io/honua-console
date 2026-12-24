namespace Honua.Console.Shell.Models;

// The server stores visibility rules on fields only. The rule of a section is therefore the rule that its
// fields without a rule of their own share, and those fields are marked as following the section.
public static class StudioFormSectionRule
{
    public static FormBuilderVisibilitySpec? Of(IReadOnlyList<StudioFormFieldEditor> fields, string sectionName) =>
        MembersOf(fields, sectionName).FirstOrDefault(IsMarkedAsFollowing) is { } follower ? RuleOf(follower) : null;

    public static bool IsFollowedBy(StudioFormFieldEditor field, IReadOnlyList<StudioFormFieldEditor> fields) =>
        IsMarkedAsFollowing(field) && RuleOf(field) == Of(fields, field.Group);

    public static bool HasOwnRule(StudioFormFieldEditor field, IReadOnlyList<StudioFormFieldEditor> fields) =>
        HasRule(field) && !IsFollowedBy(field, fields);

    public static IReadOnlyList<StudioFormFieldEditor> MembersOf(IReadOnlyList<StudioFormFieldEditor> fields, string sectionName) =>
        fields.Where(field => NameOf(field.Group) is { } name && name == NameOf(sectionName)).ToArray();

    public static void Change(IReadOnlyList<StudioFormFieldEditor> fields, string sectionName, FormBuilderVisibilitySpec rule)
    {
        var members = MembersOf(fields, sectionName);
        var isNewRule = Of(fields, sectionName) is null;
        var followers = members
            .Where(field => isNewRule ? !HasRule(field) : IsFollowedBy(field, fields))
            .Where(field => !IsTriggerOf(rule, field))
            .ToArray();
        foreach (var field in members)
        {
            field.FollowedSection = string.Empty;
        }

        foreach (var field in followers)
        {
            Follow(field, sectionName, rule);
        }
    }

    public static void Move(IReadOnlyList<StudioFormFieldEditor> fields, StudioFormFieldEditor field, string? sectionName)
    {
        var isSameSection = NameOf(field.Group) == NameOf(sectionName);
        field.Group = sectionName ?? string.Empty;
        if (!isSameSection)
        {
            Join(fields, field);
        }
    }

    // A field that brings a rule keeps it as its own, also when that rule came from the section it leaves.
    public static void Join(IReadOnlyList<StudioFormFieldEditor> fields, StudioFormFieldEditor field)
    {
        field.FollowedSection = string.Empty;
        if (!HasRule(field) && Of(fields, field.Group) is { } rule && !IsTriggerOf(rule, field))
        {
            Follow(field, field.Group, rule);
        }
    }

    public static bool IsTriggerOf(FormBuilderVisibilitySpec? rule, StudioFormFieldEditor field) =>
        StudioFormPackageMapper.IsSameId(field.FieldId?.Trim(), rule?.DependsOn?.Trim());

    internal static bool IsMarkedAsFollowing(StudioFormFieldEditor field) =>
        HasRule(field) && NameOf(field.FollowedSection) is { } followed && followed == NameOf(field.Group);

    private static void Follow(StudioFormFieldEditor field, string sectionName, FormBuilderVisibilitySpec rule)
    {
        field.VisibilityDependsOn = rule.DependsOn ?? string.Empty;
        field.VisibilityOperator = rule.Operator ?? "equals";
        field.VisibilityValue = rule.Value ?? string.Empty;
        field.FollowedSection = HasRule(field) ? sectionName : string.Empty;
    }

    private static bool HasRule(StudioFormFieldEditor field) => !string.IsNullOrWhiteSpace(field.VisibilityDependsOn);

    private static FormBuilderVisibilitySpec RuleOf(StudioFormFieldEditor field) =>
        new(field.VisibilityDependsOn, field.VisibilityOperator, field.VisibilityValue);

    private static string? NameOf(string? sectionName) => StudioFormPackageMapper.NullIfBlank(sectionName);
}
