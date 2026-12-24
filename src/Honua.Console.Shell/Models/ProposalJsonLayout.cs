using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Honua.Console.Shell.Models;

internal sealed class ProposalJsonLayout
{
    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Action<Utf8JsonWriter, string> _writeText;
    private readonly Action<Utf8JsonWriter, string> _writeArguments;

    private ProposalJsonLayout(Action<Utf8JsonWriter, string> writeText, Action<Utf8JsonWriter, string> writeArguments)
    {
        _writeText = writeText;
        _writeArguments = writeArguments;
    }

    public static (string Text, bool IsShortened) Preview(JsonElement root)
    {
        var isShortened = false;
        var layout = new ProposalJsonLayout(WriteShortened, WriteShortened);
        return (layout.LayOut(root), isShortened);

        void WriteShortened(Utf8JsonWriter writer, string text)
        {
            var shown = ProposalParameters.Shorten(text);
            isShortened |= !string.Equals(shown, text, StringComparison.Ordinal);
            writer.WriteStringValue(shown);
        }
    }

    public static string Complete(JsonElement root)
    {
        var plain = new ProposalJsonLayout(WriteWhole, WriteWhole);
        return new ProposalJsonLayout(WriteWhole, WriteAsJson).LayOut(root);

        static void WriteWhole(Utf8JsonWriter writer, string text) => writer.WriteStringValue(text);

        void WriteAsJson(Utf8JsonWriter writer, string text)
        {
            if (ProposalJsonText.TryParse(text) is { } arguments)
            {
                plain.Write(writer, arguments);
            }
            else
            {
                WriteWhole(writer, text);
            }
        }
    }

    private string LayOut(JsonElement root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            Write(writer, root);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(writer, element);
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                _writeText(writer, element.GetString()!);
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private void WriteObject(Utf8JsonWriter writer, JsonElement element)
    {
        writer.WriteStartObject();
        foreach (var property in element.EnumerateObject())
        {
            writer.WritePropertyName(property.Name);
            if (property.Value.ValueKind == JsonValueKind.String && property.NameEquals(ProposalParameters.ArgumentsMember))
            {
                _writeArguments(writer, property.Value.GetString()!);
            }
            else
            {
                Write(writer, property.Value);
            }
        }

        writer.WriteEndObject();
    }
}
