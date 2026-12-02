using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace DbMcp.Data.Configuration;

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

    public string GetDatabaseName()
    {
        return Engine switch
        {
            DatabaseEngine.Postgres => new NpgsqlConnectionStringBuilder(ConnectionString).Database ?? "",
            DatabaseEngine.SqlServer => new SqlConnectionStringBuilder(ConnectionString).InitialCatalog,
            // Snowflake names the database with the key db=.
            DatabaseEngine.Snowflake => new System.Data.Common.DbConnectionStringBuilder { ConnectionString = ConnectionString }
                .TryGetValue("db", out var db) ? db?.ToString() ?? "" : "",
            _ => ""
        };
    }
}
