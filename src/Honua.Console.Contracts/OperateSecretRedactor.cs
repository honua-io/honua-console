using System.Text.RegularExpressions;

namespace Honua.Console.Contracts;

public static partial class OperateSecretRedactor
{
    private const string RedactedValue = "[redacted]";

    public static string Redact(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var redacted = RawConnectionStringPattern().Replace(value, RedactedValue);
        redacted = NamedConnectionStringPattern().Replace(redacted, match => $"{match.Groups["name"].Value}={RedactedValue}");
        redacted = AuthorizationHeaderPattern().Replace(redacted, match => $"{match.Groups["prefix"].Value}{RedactedValue}");
        redacted = BearerPattern().Replace(redacted, $"Bearer {RedactedValue}");
        redacted = UrlCredentialsPattern().Replace(redacted, match => $"{match.Groups["scheme"].Value}{RedactedValue}@");
        redacted = SecretReferencePattern().Replace(redacted, match =>
        {
            var scope = match.Groups["scope"].Value;
            var identifier = match.Groups["identifier"].Value;
            return $"secret://{scope}/{identifier}/{RedactedValue}";
        });
        redacted = SensitiveKeyValuePattern().Replace(redacted, match => $"{match.Groups["name"].Value}={RedactedValue}");

        return redacted;
    }

    [GeneratedRegex(
        @"(?ix)
        \b
        (?:
            Server|Host|Data\ Source|Address|Addr|Network\ Address|Database|Initial\ Catalog
        )\s*=\s*[^;\r\n]+
        (?:
            ;
            [^;\r\n=]+\s*=\s*[^;\r\n]+
        ){2,}
        ;?",
        RegexOptions.CultureInvariant)]
    private static partial Regex RawConnectionStringPattern();

    [GeneratedRegex(
        @"(?ix)
        \b(?<name>connection(?:[_\s-]?string)?)\s*[:=]\s*
        (?=[^\r\n]*(?:=|://))
        (?:""[^""]*""|'[^']*'|[^\r\n]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex NamedConnectionStringPattern();

    [GeneratedRegex(
        @"(?i)(?<prefix>\bAuthorization\s*:\s*(?:Bearer|Basic)\s+)[A-Za-z0-9._~+/=-]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationHeaderPattern();

    [GeneratedRegex(
        @"(?i)\bBearer\s+[A-Za-z0-9._~+/=-]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(
        @"(?i)(?<scheme>\b[a-z][a-z0-9+.-]*://)(?:[^/\s:@]*:[^/\s]+|[^/\s?#]+)@",
        RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentialsPattern();

    [GeneratedRegex(
        @"secret://(?<scope>[A-Za-z0-9_.-]+)/(?<identifier>[A-Za-z0-9_.-]+)(?:/[A-Za-z0-9_.:/@+-]+)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretReferencePattern();

    [GeneratedRegex(
        @"(?ix)
        \b(?<name>[\w-]*?(?:
            password|passwd|pwd|passcode|
            api[_\s-]?key|
            access[_\s-]?key|
            account[_\s-]?key|
            access[_\s-]?token|
            refresh[_\s-]?token|
            client[_\s-]?secret|
            shared[_\s-]?secret|
            (?:secret|token)(?=[""']?\s*(?:=|:\s*[""']))
        ))[""']?\s*[:=]\s*
        (?:""[^""]*""|'[^']*'|[^;,\s]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveKeyValuePattern();
}
