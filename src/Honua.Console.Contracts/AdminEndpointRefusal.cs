namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminEndpointIssue
{
    // The server answered that it did not carry out the request. Other failures leave the outcome open.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsRefusal => State != ConsoleWriteOutcome.UnverifiedState && StatusCode is >= 400 and < 500 and not 408;

    // The Console did not send the request, so no server received it.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NotSent { get; init; }

    // The detail is the server's own text and not one that the Console chose for the status.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasServerReason { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool LeavesChangeOpen => !IsRefusal && !NotSent;

    // For a write: without an answer of the server it is not known whether the change was stored.
    public HonuaAdminEndpointIssue AsWriteOutcome() => State == "Unavailable" && StatusCode is null or 502 or 504
        ? this with { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail }
        : this;
}
