using System.Text.RegularExpressions;
using Honua.Console.Contracts;
using Honua.Console.Shell.Security;

namespace Honua.Console.Shell.Models;

internal sealed partial class DiscoveryMetadataDraft
{
    private const int MaxContactUrlLength = 2048;
    private const int MaxContactPhoneLength = 64;

    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Keywords { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string Attribution { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string Fees { get; set; } = string.Empty;
    public string AccessConstraints { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public string ContactUrl { get; set; } = string.Empty;
    public string ContactPhone { get; set; } = string.Empty;
    public Dictionary<string, string> CustomValues { get; private init; } = new(StringComparer.Ordinal);

    public static DiscoveryMetadataDraft FromResponse(DiscoveryMetadataResponse? response) => new()
    {
        Title = response?.Title ?? string.Empty,
        Description = response?.Description ?? string.Empty,
        Keywords = string.Join('\n', response?.Keywords ?? []),
        License = response?.License ?? string.Empty,
        Attribution = response?.Attribution ?? string.Empty,
        Publisher = response?.Publisher ?? string.Empty,
        Fees = response?.Fees ?? string.Empty,
        AccessConstraints = response?.AccessConstraints ?? string.Empty,
        ContactName = response?.ContactPoint?.Name ?? string.Empty,
        ContactEmail = response?.ContactPoint?.Email ?? string.Empty,
        ContactUrl = response?.ContactPoint?.Url ?? string.Empty,
        ContactPhone = response?.ContactPoint?.Phone ?? string.Empty,
        CustomValues = DiscoveryCustomFieldValues.FromResponse(response),
    };

    public int CountChanges(DiscoveryMetadataResponse? saved)
    {
        if (saved is null) return 0;
        var count = 0;
        if (Title != (saved.Title ?? string.Empty)) count++;
        if (Description != (saved.Description ?? string.Empty)) count++;
        if (Keywords != string.Join('\n', saved.Keywords)) count++;
        if (License != (saved.License ?? string.Empty)) count++;
        if (Attribution != (saved.Attribution ?? string.Empty)) count++;
        if (Publisher != (saved.Publisher ?? string.Empty)) count++;
        if (Fees != (saved.Fees ?? string.Empty)) count++;
        if (AccessConstraints != (saved.AccessConstraints ?? string.Empty)) count++;
        if (ContactName != (saved.ContactPoint?.Name ?? string.Empty)) count++;
        if (ContactEmail != (saved.ContactPoint?.Email ?? string.Empty)) count++;
        if (ContactUrl != (saved.ContactPoint?.Url ?? string.Empty)) count++;
        if (ContactPhone != (saved.ContactPoint?.Phone ?? string.Empty)) count++;
        var savedCustom = DiscoveryCustomFieldValues.FromResponse(saved);
        count += CustomValues.Count(pair => pair.Value != savedCustom.GetValueOrDefault(pair.Key, string.Empty));
        return count;
    }

    public string? Validate(DiscoveryMetadataResponse saved)
    {
        if (DiscoveryCustomFieldValues.Validate(CustomValues, saved.CustomFieldSchemas) is { } customError)
            return customError;

        var email = ContactEmail.Trim();
        if (email.Length > 0 && !HasValidEmailShape(email))
            return "Contact email must include a local part and domain separated by @ without spaces.";

        var url = ContactUrl.Trim();
        if (url.Length > MaxContactUrlLength)
            return $"Contact URL must not exceed {MaxContactUrlLength} characters.";
        if (url.Length > 0 && ConsoleSafeUrl.NormalizeHttpUrl(url) is null)
            return "Contact URL must be an absolute HTTP or HTTPS URL without embedded credentials.";

        var phone = ContactPhone.Trim();
        if (phone.Length > MaxContactPhoneLength || (phone.Length > 0 && !PhonePattern().IsMatch(phone)))
            return $"Contact phone must be a dialable telephone number of at most {MaxContactPhoneLength} characters.";

        return null;
    }

    public DiscoveryMetadataUpdateRequest ToUpdateRequest(DiscoveryMetadataResponse saved) => new()
    {
        Etag = saved.Etag,
        Title = EditedDiscoveryText(Title, saved.Title),
        Description = EditedDiscoveryText(Description, saved.Description),
        Keywords = EditedKeywords(Keywords, saved.Keywords),
        License = EditedOptionalField(License, saved.License),
        Attribution = EditedOptionalField(Attribution, saved.Attribution),
        Publisher = EditedOptionalField(Publisher, saved.Publisher),
        Fees = EditedOptionalField(Fees, saved.Fees),
        AccessConstraints = EditedOptionalField(AccessConstraints, saved.AccessConstraints),
        ContactPoint = EditedContactPoint(saved.ContactPoint),
        CustomFields = DiscoveryCustomFieldValues.Edited(CustomValues, saved),
    };

    private DiscoveryContactPoint? EditedContactPoint(DiscoveryContactPoint? saved)
    {
        var unchanged = ContactName == (saved?.Name ?? string.Empty)
            && ContactEmail == (saved?.Email ?? string.Empty)
            && ContactUrl == (saved?.Url ?? string.Empty)
            && ContactPhone == (saved?.Phone ?? string.Empty);
        if (unchanged) return null;

        return new DiscoveryContactPoint
        {
            Name = TrimmedOrNull(ContactName),
            Email = TrimmedOrNull(ContactEmail),
            Url = TrimmedOrNull(ContactUrl),
            Phone = TrimmedOrNull(ContactPhone),
        };
    }

    private static string? EditedDiscoveryText(string current, string? saved) => current == (saved ?? string.Empty)
        ? saved : string.IsNullOrWhiteSpace(current) ? null : current;

    private static string[] EditedKeywords(string current, IReadOnlyList<string> saved) => current == string.Join('\n', saved)
        ? saved.ToArray() : current.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string? EditedOptionalField(string current, string? saved) =>
        current == (saved ?? string.Empty) ? null : current.Trim();

    private static string? TrimmedOrNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool HasValidEmailShape(string value)
    {
        var separator = value.IndexOf('@');
        return separator > 0
            && separator == value.LastIndexOf('@')
            && separator < value.Length - 1
            && !string.IsNullOrWhiteSpace(value[..separator])
            && !string.IsNullOrWhiteSpace(value[(separator + 1)..])
            && value.All(character => !char.IsWhiteSpace(character) && !char.IsControl(character));
    }

    [GeneratedRegex(@"^\+?[0-9(][0-9 ()./-]*[0-9](?: ?(?:x|ext\.?) ?[0-9]+)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PhonePattern();
}
