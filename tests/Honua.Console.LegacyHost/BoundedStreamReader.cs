using System.Text;

namespace Honua.Console.Web;

internal static class BoundedStreamReader
{
    internal static async Task<byte[]?> ReadBytesOrNullAsync(
        Stream source,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) != 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    internal static async Task<string?> ReadUtf8OrNullAsync(
        HttpContent content,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var bytes = await ReadBytesOrNullAsync(stream, maxBytes, cancellationToken);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }
}
