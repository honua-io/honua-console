using System.Globalization;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

public static class FormBuilderLogicEvaluator
{
    public static bool IsFieldVisible(
        StudioFormFieldEditor field,
        IReadOnlyDictionary<string, string> values)
    {
        if (field.Hidden)
        {
            return false;
        }

        var dependsOn = field.VisibilityDependsOn?.Trim();
        if (string.IsNullOrEmpty(dependsOn))
        {
            return true;
        }

        values.TryGetValue(dependsOn, out var rawActual);
        var actual = rawActual?.Trim() ?? string.Empty;
        var expected = field.VisibilityValue?.Trim() ?? string.Empty;
        var op = string.IsNullOrWhiteSpace(field.VisibilityOperator)
            ? "equals"
            : field.VisibilityOperator.Trim();

        return EvaluateOperator(op, actual, expected);
    }

    public static string FormatRuleSummary(
        FormBuilderVisibilitySpec rule,
        IReadOnlyList<StudioFormFieldEditor> fields)
    {
        if (string.IsNullOrWhiteSpace(rule.DependsOn))
        {
            return string.Empty;
        }

        var targetField = fields.FirstOrDefault(f =>
            string.Equals(f.FieldId?.Trim(), rule.DependsOn.Trim(), StringComparison.OrdinalIgnoreCase));
        var targetLabel = targetField is not null && !string.IsNullOrWhiteSpace(targetField.Label)
            ? targetField.Label
            : rule.DependsOn.Trim();

        return (rule.Operator ?? "equals").Trim().ToLowerInvariant() switch
        {
            "isempty" => $"If {targetLabel} is empty",
            "isnotempty" => $"If {targetLabel} is filled",
            "notequals" => $"If {targetLabel} != \"{rule.Value}\"",
            "contains" => $"If {targetLabel} contains \"{rule.Value}\"",
            "gt" => $"If {targetLabel} > {rule.Value}",
            "gte" => $"If {targetLabel} >= {rule.Value}",
            "lt" => $"If {targetLabel} < {rule.Value}",
            "lte" => $"If {targetLabel} <= {rule.Value}",
            "in" => $"If {targetLabel} in [{rule.Value}]",
            _ => $"If {targetLabel} = \"{rule.Value}\""
        };
    }

    public static IReadOnlyList<FormBuilderPreviewValidationIssue> ValidatePreviewSubmission(
        IReadOnlyList<StudioFormFieldEditor> fields,
        IReadOnlyDictionary<string, string> values)
    {
        var issues = new List<FormBuilderPreviewValidationIssue>();

        foreach (var field in fields)
        {
            if (IsFieldVisible(field, values))
            {
                ValidateVisibleField(field, values, issues);
            }
        }

        return issues;
    }

    private static void ValidateVisibleField(
        StudioFormFieldEditor field,
        IReadOnlyDictionary<string, string> values,
        List<FormBuilderPreviewValidationIssue> issues)
    {
        var key = string.IsNullOrWhiteSpace(field.FieldId) ? field.Label : field.FieldId.Trim();
        var label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label;
        values.TryGetValue(key, out var raw);
        var val = raw?.Trim() ?? string.Empty;

        if (field.Required && string.IsNullOrEmpty(val))
        {
            issues.Add(BuildIssue(field, key, $"{label} is required."));
            return;
        }

        if (string.IsNullOrEmpty(val))
        {
            return;
        }

        if (!StudioFormFieldValue.IsValid(field.Type, val))
        {
            issues.Add(BuildIssue(field, key, $"{label} must be {StudioFormFieldValue.DescribeKind(field.Type)}."));
            return;
        }

        ValidateRangeDomain(field, val, issues);
        ValidateDeclarativeRule(field, val, issues);
    }

    private static void ValidateRangeDomain(
        StudioFormFieldEditor field,
        string val,
        List<FormBuilderPreviewValidationIssue> issues)
    {
        if (!string.Equals(field.DomainKind, "range", StringComparison.OrdinalIgnoreCase)
            || JsonNumberText.Parse(val) is not { } numVal)
        {
            return;
        }

        var key = string.IsNullOrWhiteSpace(field.FieldId) ? field.Label : field.FieldId.Trim();
        var label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label;

        if (JsonNumberText.Parse(field.RangeMin) is { } min && !JsonNumberText.AreInOrder(min, numVal))
        {
            issues.Add(BuildIssue(field, key, $"{label} must be at least {field.RangeMin}."));
        }

        if (JsonNumberText.Parse(field.RangeMax) is { } max && !JsonNumberText.AreInOrder(numVal, max))
        {
            issues.Add(BuildIssue(field, key, $"{label} must be at most {field.RangeMax}."));
        }
    }

    private static void ValidateDeclarativeRule(
        StudioFormFieldEditor field,
        string val,
        List<FormBuilderPreviewValidationIssue> issues)
    {
        var ruleType = field.ValidationType?.Trim() ?? "none";
        if (string.Equals(ruleType, "none", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(field.ValidationValue))
        {
            return;
        }

        var key = string.IsNullOrWhiteSpace(field.FieldId) ? field.Label : field.FieldId.Trim();
        var label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label;
        var customMsg = string.IsNullOrWhiteSpace(field.ValidationMessage) ? null : field.ValidationMessage.Trim();

        var violation = EvaluateRuleViolation(ruleType, field.ValidationValue, val);
        if (violation is not null)
        {
            issues.Add(BuildIssue(field, key, customMsg ?? $"{label} {violation}"));
        }
    }

    private static string? EvaluateRuleViolation(string ruleType, string threshold, string val) =>
        ruleType switch
        {
            "minLength" when int.TryParse(threshold, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minLen) && val.Length < minLen =>
                $"must be at least {minLen} characters.",
            "maxLength" when int.TryParse(threshold, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxLen) && val.Length > maxLen =>
                $"must be at most {maxLen} characters.",
            "min" when ParseNonFinite(val) =>
                "must be a finite number.",
            "min" when ParseFloat(val) is { } vMin && ParseFloat(threshold) is { } tMin && vMin < tMin =>
                $"must be >= {threshold}.",
            "max" when ParseNonFinite(val) =>
                "must be a finite number.",
            "max" when ParseFloat(val) is { } vMax && ParseFloat(threshold) is { } tMax && vMax > tMax =>
                $"must be <= {threshold}.",
            "regex" when !MatchesRegex(val, threshold) =>
                "does not match the required pattern.",
            _ => null
        };

    private static bool MatchesRegex(string val, string pattern)
    {
        try
        {
            return Regex.IsMatch(val, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(150));
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static FormBuilderPreviewValidationIssue BuildIssue(StudioFormFieldEditor field, string key, string message)
    {
        var label = string.IsNullOrWhiteSpace(field.Label) ? key : field.Label;
        return string.Equals(field.ConstraintEnforcement, "soft", StringComparison.OrdinalIgnoreCase)
            ? FormBuilderPreviewValidationIssue.Warning(key, label, message)
            : FormBuilderPreviewValidationIssue.Error(key, label, message);
    }

    private static bool EvaluateOperator(string op, string actual, string expected) =>
        op.ToLowerInvariant() switch
        {
            "equals" or "eq" or "==" => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "notequals" or "neq" or "!=" => !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "contains" => !string.IsNullOrEmpty(expected) && actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            "isempty" => string.IsNullOrEmpty(actual),
            "isnotempty" => !string.IsNullOrEmpty(actual),
            "gt" or "greaterthan" => CompareNumeric(actual, expected, static (a, b) => a > b),
            "gte" => CompareNumeric(actual, expected, static (a, b) => a >= b),
            "lt" or "lessthan" => CompareNumeric(actual, expected, static (a, b) => a < b),
            "lte" => CompareNumeric(actual, expected, static (a, b) => a <= b),
            "in" => MatchesList(actual, expected),
            _ => true
        };

    private static double? ParseFloat(string? raw) =>
        double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        && double.IsFinite(parsed)
            ? parsed
            : null;

    private static bool ParseNonFinite(string? raw) =>
        double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        && !double.IsFinite(parsed);

    private static bool CompareNumeric(string actual, string expected, Func<double, double, bool> compare) =>
        ParseFloat(actual) is { } a && ParseFloat(expected) is { } b && compare(a, b);

    private static bool MatchesList(string actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        var parts = expected.Trim().TrimStart('[').TrimEnd(']')
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('"', '\''));
        return parts.Any(p => string.Equals(p, actual, StringComparison.OrdinalIgnoreCase));
    }
}
