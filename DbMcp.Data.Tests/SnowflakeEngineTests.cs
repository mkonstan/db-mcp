using DbMcp.Core.Configuration;
using DbMcp.Core.Engines;
using DbMcp.Data.Snowflake;
using DbMcp.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Snowflake.Data.Client;

namespace DbMcp.Data.Tests;

/// <summary>Offline checks of the Snowflake engine: the SQL it writes and how it escapes names. A live
/// Snowflake account is still needed to prove the queries run.</summary>
public class SnowflakeEngineTests
{
    private readonly SnowflakeEngine _engine = new();

    [Theory]
    [InlineData("orders", "'orders'")]
    [InlineData("o'brien", "'o''brien'")]
    [InlineData(@"a\b", @"'a\\b'")]
    [InlineData(@"x\' OR 1=1 --", @"'x\\'' OR 1=1 --'")]
    public void A_literal_escapes_quotes_and_backslashes(string value, string expected)
    {
        Assert.Equal(expected, SnowflakeEngine.Literal(value));
    }

    [Fact]
    public void A_lower_case_name_also_matches_its_upper_case_form()
    {
        Assert.Equal("(table_name = 'orders' OR table_name = 'ORDERS')", SnowflakeEngine.NameMatches("table_name", "orders"));
    }

    [Fact]
    public void An_upper_case_name_matches_only_itself()
    {
        Assert.Equal("table_name = 'ORDERS'", SnowflakeEngine.NameMatches("table_name", "ORDERS"));
    }

    [Theory]
    [InlineData("orders", null, "orders")]
    [InlineData("orders", "public", "public.orders")]
    [InlineData("Order Lines", "Sales", "Sales.\"Order Lines\"")]
    [InlineData("a\"b", null, "\"a\"\"b\"")]
    [InlineData("x; DROP TABLE y", null, "\"x; DROP TABLE y\"")]
    public void A_show_command_names_the_table_as_a_safe_identifier(string table, string? schema, string expected)
    {
        Assert.Equal(expected, SnowflakeEngine.QualifiedName(table, schema));
    }

    [Fact]
    public void Describe_filters_by_table_and_schema_without_parameters()
    {
        var sql = _engine.DescribeTableSql("orders", "sales");

        Assert.Contains("FROM information_schema.columns", sql);
        Assert.Contains("(table_name = 'orders' OR table_name = 'ORDERS')", sql);
        Assert.Contains("(table_schema = 'sales' OR table_schema = 'SALES')", sql);
        Assert.DoesNotContain("@", sql);
    }

    [Fact]
    public void Keys_come_from_show_commands_and_indexes_are_always_empty()
    {
        Assert.Equal("SHOW PRIMARY KEYS IN TABLE sales.orders", _engine.PrimaryKeysSql("orders", "sales"));
        Assert.Equal("SHOW IMPORTED KEYS IN TABLE sales.orders", _engine.ForeignKeysSql("orders", "sales"));
        Assert.Contains("WHERE 1 = 0", _engine.IndexesSql("orders", "sales"));
    }

    [Fact]
    public void List_tables_without_a_schema_skips_the_information_schema()
    {
        var sql = _engine.ListTablesSql(null);

        Assert.Contains("table_schema <> 'INFORMATION_SCHEMA'", sql);
        Assert.Contains("row_count AS approximate_row_count", sql);
    }

    [Fact]
    public void The_connection_is_the_snowflake_driver_and_opens_nothing()
    {
        using var connection = _engine.CreateConnection("account=acme;user=u;password=p;db=SALES_DB");

        Assert.IsType<SnowflakeDbConnection>(connection);
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void A_snowflake_connection_reports_its_database_from_db()
    {
        var connectionString = "account=acme;user=u;password=p;db=SALES_DB;schema=PUBLIC";

        Assert.Equal("SALES_DB", _engine.DatabaseName(connectionString));
    }

    [Fact]
    public void A_configured_snowflake_connection_is_listed_with_its_engine()
    {
        var svc = new DatabaseService(
            new() { ["sf"] = new() { Engine = DatabaseEngine.Snowflake, ConnectionString = "account=acme;user=u;password=p;db=SALES_DB" } },
            TestEngines.All,
            NullLogger<DatabaseService>.Instance, new ResilienceSettings(), new DatabaseSettings());

        var only = Assert.Single(svc.ListConnections());
        Assert.Equal("Snowflake", only["engine"]);
        Assert.Equal("SALES_DB", only["database"]);
    }
}
