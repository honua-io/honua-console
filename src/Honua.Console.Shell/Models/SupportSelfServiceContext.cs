using System.Text;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record SupportSelfServiceContext
{
    public IReadOnlyList<SupportKbRecord> ViewedKb { get; init; } = [];

    public bool HasActivity => ViewedKb.Count > 0;

    public string ToSymptomContext()
    {
        if (!HasActivity)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine("--- L0 self-service (KB) ---");

        if (ViewedKb.Count > 0)
        {
            builder.AppendLine($"KB articles viewed ({ViewedKb.Count}):");
            foreach (var record in ViewedKb)
            {
                var code = string.IsNullOrWhiteSpace(record.FaultCode) ? record.Id : record.FaultCode;
                builder.AppendLine($"  - {record.Title} [{code}]");
            }
        }

        return builder.ToString().TrimEnd();
    }
}
