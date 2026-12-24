namespace Honua.Console.Contracts;

public enum ConsoleAuthorityCheck
{
    Current,
    Changed,

    // The server gave no usable answer, so the operator may or may not have changed.
    Unconfirmed,
}
