namespace Honua.Console.Shell.Models;

// A change that was sent without an answer that says whether the server made it.
public sealed record UnconfirmedPublicationChange(string Reason, long RevisionBefore)
{
    // Empty until the publication is read after the change.
    public long? LiveRevision { get; init; }

    public bool NeedsRead => LiveRevision is null;

    public string Message => LiveRevision switch
    {
        null => $"Not confirmed: the change may be live. {Reason} Read the publication again before you make another change.",
        { } live when live == RevisionBefore =>
            $"Not confirmed. {Reason} Revision {live} was live when this page last read the publication, the same as before. The change can still arrive, so read again before you repeat it.",
        { } live =>
            $"Not confirmed. {Reason} Revision {live} was live when this page last read the publication. Before, it was revision {RevisionBefore}. Check the versions before you repeat the change."
    };
}
