using System.Data.Common;
using System.Text.RegularExpressions;
using DbMcp.Core.Configuration;
using DbMcp.Core.Engines;
using Microsoft.Extensions.Logging;
using Polly;
using Snowflake.Data.Client;

namespace DbMcp.Data.Snowflake;

/// <summary>Snowflake: the schema-browsing SQL for one Snowflake database (the connection string's <c>db=</c>).</summary>
/// <remarks>
/// <para>
/// WHY table and schema names are written into the SQL as escaped literals instead of bound as
/// parameters (what the other engines do): the Snowflake .NET driver binds positional <c>?</c> parameters
/// named "1", "2", ..., not the <c>@table</c>/<c>@schema</c> names the shared describe code passes, and
/// primary and foreign keys can only be read with <c>SHOW</c> commands, which take no parameters at all.
/// Literals are escaped by <see cref="Literal"/> and identifiers by <see cref="Identifier"/>; the values
/// are table and schema names the caller asked about, and the tools that run arbitrary SQL exist anyway.
/// </para>
/// <para>
/// WHY a name matches as written or upper-cased: Snowflake stores unquoted identifiers upper-cased, so a
/// caller asking for <c>orders</c> means <c>ORDERS</c>; a quoted mixed-case name still matches exactly.
/// </para>
/// <para>
/// Snowflake keeps primary and foreign keys in <c>SHOW PRIMARY KEYS</c> / <c>SHOW IMPORTED KEYS</c>
/// (its information schema has no key-column view), so those two answers carry SHOW's own columns
/// (<c>column_name</c>, <c>pk_table_name</c>, <c>fk_column_name</c>, ...). Standard Snowflake tables have no
/// indexes, so the index answer is always empty.
/// </para>
/// </remarks>
public sealed partial class SnowflakeEngine : IDbEngine
{
    /// <summary>The name connections use for this engine (<c>"Engine": "Snowflake"</c>).</summary>
    public const string Name = "Snowflake";
    string IDbEngine.Name => Name;

    public string Dialect =>
        "Snowflake: write Snowflake SQL. Unquoted identifiers fold to UPPER case (\"double quotes\" keep case); "
        + "use LIMIT n, QUALIFY for window filters, CURRENT_TIMESTAMP(), :: or TRY_CAST casts, and "
        + "LATERAL FLATTEN / col:path for semi-structured VARIANT data; tables are database.schema.table. "
        + "Queries run on the connection's warehouse.";

    /// <remarks>Snowflake names the database with the key <c>db=</c>.</remarks>
    public string DatabaseName(string connectionString) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }.TryGetValue("db", out var db)
            ? db?.ToString() ?? ""
            : "";

    public DbConnection CreateConnection(string connectionString)
        => new SnowflakeDbConnection { ConnectionString = connectionString };

    public string ListSchemasSql =>
        """
        SELECT schema_name
        FROM information_schema.schemata
        WHERE schema_name <> 'INFORMATION_SCHEMA'
        ORDER BY schema_name
        """;

    public string ListTablesSql(string? schema)
    {
        var filter = string.IsNullOrEmpty(schema)
            ? "AND table_schema <> 'INFORMATION_SCHEMA'"
            : "AND " + NameMatches("table_schema", schema);

        return $"""
            SELECT table_schema AS schema_name,
                   table_name,
                   CASE table_type WHEN 'BASE TABLE' THEN 'TABLE' ELSE table_type END AS type,
                   row_count AS approximate_row_count
            FROM information_schema.tables
            WHERE 1 = 1
              {filter}
            ORDER BY table_schema, table_name
            """;
    }

    public string DescribeTableSql(string table, string? schema)
    {
        var schemaFilter = string.IsNullOrEmpty(schema) ? "" : "AND " + NameMatches("table_schema", schema);

        return $"""
            SELECT column_name, data_type, is_nullable, column_default, ordinal_position
            FROM information_schema.columns
            WHERE {NameMatches("table_name", table)}
              {schemaFilter}
            ORDER BY ordinal_position
            """;
    }

    public string PrimaryKeysSql(string table, string? schema) => $"SHOW PRIMARY KEYS IN TABLE {QualifiedName(table, schema)}";

    public string IndexesSql(string table, string? schema) =>
        "SELECT NULL AS index_name, NULL AS index_definition WHERE 1 = 0";

    public string ForeignKeysSql(string table, string? schema) => $"SHOW IMPORTED KEYS IN TABLE {QualifiedName(table, schema)}";

    /// <summary>No retries: Snowflake's transient failures are not told apart here, and retrying a write
    /// or a timed-out query would repeat it. Only the outer timeout, as for the other engines.</summary>
    public ResiliencePipeline BuildResiliencePipeline(ResilienceSettings resilience, DatabaseSettings database, ILogger logger)
    {
        var builder = new ResiliencePipelineBuilder();
        if (resilience.Timeout.Enabled)
            builder.AddTimeout(TimeSpan.FromSeconds(database.CommandTimeoutSeconds + 5));
        return builder.Build();
    }

    /// <summary><c>column = 'name'</c>, also matching the upper-cased name when the caller wrote it in another case.</summary>
    internal static string NameMatches(string column, string name)
    {
        var upper = name.ToUpperInvariant();
        return upper == name
            ? $"{column} = {Literal(name)}"
            : $"({column} = {Literal(name)} OR {column} = {Literal(upper)})";
    }

    /// <summary>A Snowflake string literal. Both the quote and the backslash are escapes inside one.</summary>
    internal static string Literal(string value) => "'" + value.Replace("\\", "\\\\").Replace("'", "''") + "'";

    /// <summary><c>schema.table</c> for a SHOW command, each part as written when it is a plain identifier
    /// (so Snowflake upper-cases it as usual), otherwise double-quoted.</summary>
    internal static string QualifiedName(string table, string? schema) =>
        string.IsNullOrEmpty(schema) ? Identifier(table) : $"{Identifier(schema)}.{Identifier(table)}";

    internal static string Identifier(string name) =>
        PlainIdentifier().IsMatch(name) ? name : "\"" + name.Replace("\"", "\"\"") + "\"";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_$]*$")]
    private static partial Regex PlainIdentifier();
}
