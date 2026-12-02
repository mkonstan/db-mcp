using System.Data.Common;
using DbMcp.Core.Configuration;
using Microsoft.Extensions.Logging;
using Polly;

namespace DbMcp.Core.Engines;

public interface IDbEngine
{
    /// <summary>The name a connection gives in <c>"Engine"</c> and list_connections reports, e.g. <c>SqlServer</c>.
    /// Each engine owns its name; the host registers engines under it (<see cref="EngineRegistry"/>).</summary>
    string Name { get; }

    /// <summary>What database this is and which SQL dialect to write for it, shown with each connection in
    /// list_connections so the model writes the right SQL on the first try (Max, 2026-12-01 22:17).</summary>
    string Dialect { get; }

    /// <summary>The database a connection string points at, for list_connections; each driver names it its own way
    /// (SQL Server Initial Catalog, PostgreSQL Database, Snowflake db).</summary>
    string DatabaseName(string connectionString);

    DbConnection CreateConnection(string connectionString);
    string ListSchemasSql { get; }
    string ListTablesSql(string? schema);
    string DescribeTableSql(string table, string? schema);
    string PrimaryKeysSql(string table, string? schema);
    string IndexesSql(string table, string? schema);
    string ForeignKeysSql(string table, string? schema);
    ResiliencePipeline BuildResiliencePipeline(ResilienceSettings resilience, DatabaseSettings database, ILogger logger);
}
