using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// Carries a number as the text the operator or the server wrote, because a double rounds integers above 2^53.
internal static partial class JsonNumberText
{
    public static bool TryParse(string? text, out JsonElement number)
    {
        number = default;
        try
        {
            using var document = JsonDocument.Parse(ToJsonSpelling((text ?? string.Empty).Trim()));
            number = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return false;
        }

        return number.ValueKind == JsonValueKind.Number;
    }

    public static bool AreInOrder(JsonElement minimum, JsonElement maximum) =>
        ExactNumber.From(minimum).CompareTo(ExactNumber.From(maximum)) <= 0;

    // The same key for every spelling of one value, such as 1, 1.0 and 1e0.
    public static string KeyOf(JsonElement number) => ExactNumber.From(number).ToString();

    // Browsers accept ".5" and "007" in a number input and JSON does not.
    private static string ToJsonSpelling(string text) =>
        MissingLeadingZero().Replace(ExtraLeadingZeros().Replace(text, "$1"), "${1}0.");

    [GeneratedRegex("^(-?)0+(?=[0-9])")]
    private static partial Regex ExtraLeadingZeros();

    [GeneratedRegex(@"^(-?)\.")]
    private static partial Regex MissingLeadingZero();

    // The value is Sign * 0.Digits * 10^PointPosition, with no zero at either end of Digits.
    private readonly record struct ExactNumber(int Sign, BigInteger PointPosition, string Digits) : IComparable<ExactNumber>
    {
        public static ExactNumber From(JsonElement number)
        {
            var text = number.GetRawText();
            var parts = text.TrimStart('-').Split('e', 'E');
            var decimals = parts[0].Split('.');
            var written = string.Concat(decimals);
            var digits = written.TrimStart('0');
            if (digits.Length == 0)
            {
                return new ExactNumber(0, 0, string.Empty);
            }

            var exponent = parts.Length > 1 ? BigInteger.Parse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0;
            var pointPosition = decimals[0].Length - (written.Length - digits.Length) + exponent;
            return new ExactNumber(text[0] == '-' ? -1 : 1, pointPosition, digits.TrimEnd('0'));
        }

        public int CompareTo(ExactNumber other)
        {
            if (Sign != other.Sign)
            {
                return Sign.CompareTo(other.Sign);
            }

            var magnitude = PointPosition.CompareTo(other.PointPosition);
            return Sign * (magnitude != 0 ? magnitude : string.CompareOrdinal(Digits, other.Digits));
        }
    }
}
