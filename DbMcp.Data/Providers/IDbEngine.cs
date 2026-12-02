using System.Data.Common;
using DbMcp.Data.Configuration;
using Microsoft.Extensions.Logging;
using Polly;

namespace DbMcp.Data.Providers;

public interface IDbEngine
{
    /// <summary>What database this is and which SQL dialect to write for it, shown with each connection in
    /// list_connections so the model writes the right SQL on the first try (Max, 2026-12-01 22:17).</summary>
    string Dialect { get; }

    DbConnection CreateConnection(string connectionString);
    string ListSchemasSql { get; }
    string ListTablesSql(string? schema);
    string DescribeTableSql(string table, string? schema);
    string PrimaryKeysSql(string table, string? schema);
    string IndexesSql(string table, string? schema);
    string ForeignKeysSql(string table, string? schema);
    ResiliencePipeline BuildResiliencePipeline(ResilienceSettings resilience, DatabaseSettings database, ILogger logger);
}
