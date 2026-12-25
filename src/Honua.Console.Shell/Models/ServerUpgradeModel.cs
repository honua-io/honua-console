namespace Honua.Console.Shell.Models;

public sealed record ServerVersionInfo(
    string ServerVersion,
    string ApiVersion,
    string MetadataApiVersion,
    string MetadataSchemaVersion,
    string DeploymentEnvironment,
    DateTimeOffset ObservedAt);
