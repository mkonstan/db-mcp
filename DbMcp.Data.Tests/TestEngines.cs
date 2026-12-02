using DbMcp.Core.Engines;
using DbMcp.Data.PostgreSql;
using DbMcp.Data.Snowflake;
using DbMcp.Data.SqlServer;

namespace DbMcp.Data.Tests;

/// <summary>The three engines the server registers, in the server's order, for tests that read connections or build
/// a DatabaseService directly.</summary>
internal static class TestEngines
{
    public static EngineRegistry All => new EngineRegistry()
        .AddEngine(new PostgresEngine())
        .AddEngine(new SqlServerEngine())
        .AddEngine(new SnowflakeEngine());
}
