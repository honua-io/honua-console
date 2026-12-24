namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminEndpointIssue
{
    // The server answered that it did not carry out the request. Other failures leave the outcome open.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsRefusal => State != ConsoleWriteOutcome.UnverifiedState && StatusCode is >= 400 and < 500 and not 408;
}
