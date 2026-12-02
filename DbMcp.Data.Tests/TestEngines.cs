using DbMcp.Core.Configuration;
using DbMcp.Core.Engines;
using DbMcp.Data.PostgreSql;
using DbMcp.Data.Snowflake;
using DbMcp.Data.SqlServer;

namespace DbMcp.Data.Tests;

/// <summary>The three engines the server registers, for tests that build a DatabaseService directly.</summary>
internal static class TestEngines
{
    public static readonly IReadOnlyDictionary<DatabaseEngine, IDbEngine> All = new Dictionary<DatabaseEngine, IDbEngine>
    {
        [DatabaseEngine.Postgres] = new PostgresEngine(),
        [DatabaseEngine.SqlServer] = new SqlServerEngine(),
        [DatabaseEngine.Snowflake] = new SnowflakeEngine()
    };
}
