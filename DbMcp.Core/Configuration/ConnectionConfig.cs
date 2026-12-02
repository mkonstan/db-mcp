using System.Text.Json.Serialization;

namespace DbMcp.Core.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DatabaseEngine
{
    Postgres,
    SqlServer,
    Snowflake
}

public sealed record ConnectionEntry
{
    public required DatabaseEngine Engine { get; init; }
    public required string ConnectionString { get; init; }
}
