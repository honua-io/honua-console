namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminEndpointIssue
{
    // The server answered that it did not carry out the request. Other failures leave the outcome open.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsRefusal => State != ConsoleWriteOutcome.UnverifiedState && StatusCode is >= 400 and < 500 and not 408;

    // For a write: without an answer of the server it is not known whether the change was stored.
    public HonuaAdminEndpointIssue AsWriteOutcome() => State == "Unavailable" && StatusCode is null or 502 or 504
        ? this with { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail }
        : this;
}
