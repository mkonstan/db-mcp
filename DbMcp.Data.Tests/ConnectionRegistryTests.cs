using DbMcp.Core.Configuration;
using DbMcp.Server;
using Microsoft.Extensions.Configuration;
using DbMcp.Data.PostgreSql;
using DbMcp.Data.SqlServer;
using DbMcp.Data.Snowflake;

namespace DbMcp.Data.Tests;

public class ConnectionRegistryTests : IDisposable
{
    // Stands in for a password: no error message may ever contain it.
    private const string Secret = "Password=marker-7f3a";
    private const string PgString = "Host=fixture.invalid;Database=pg_db;" + Secret;
    private const string SqlString = "Server=fixture.invalid;Database=sql_db;" + Secret;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbmcp-registry-tests", Guid.NewGuid().ToString("N"));

    public ConnectionRegistryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string WriteFile(string json)
    {
        var path = Path.Combine(_dir, "connections.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static string Connections(string body) => $$"""{ "Connections": { {{body}} } }""";

    [Fact]
    public void A_valid_file_gives_every_connection_with_its_engine_and_string()
    {
        var path = WriteFile(Connections($$"""
            "pg": { "Engine": "Postgres", "ConnectionString": "{{PgString}}" },
            "sql": { "Engine": "SqlServer", "ConnectionString": "{{SqlString}}" }
            """));

        var connections = ConnectionRegistry.FromFile(path, TestEngines.All);

        Assert.Equal(2, connections.Count);
        Assert.Equal(PostgresEngine.Name, connections["pg"].Engine);
        Assert.Equal(PgString, connections["pg"].ConnectionString);
        Assert.Equal(SqlServerEngine.Name, connections["sql"].Engine);
        Assert.Equal(SqlString, connections["sql"].ConnectionString);
    }

    [Fact]
    public void Snowflake_is_a_known_engine()
    {
        var path = WriteFile(Connections(""" "sf": { "Engine": "Snowflake", "ConnectionString": "account=a;user=u;db=d" } """));

        Assert.Equal(SnowflakeEngine.Name, ConnectionRegistry.FromFile(path, TestEngines.All)["sf"].Engine);
    }

    [Fact]
    public void The_engine_name_ignores_letter_case_like_the_binder_did()
    {
        var path = WriteFile(Connections($$""" "pg": { "Engine": "postgres", "ConnectionString": "{{PgString}}" } """));

        Assert.Equal(PostgresEngine.Name, ConnectionRegistry.FromFile(path, TestEngines.All)["pg"].Engine);
    }

    [Fact]
    public void For_valid_settings_it_reads_exactly_what_the_binder_read()
    {
        var section = InMemory(new()
        {
            ["Connections:pg:Engine"] = "Postgres",
            ["Connections:pg:ConnectionString"] = PgString,
            ["Connections:sql:Engine"] = "SqlServer",
            ["Connections:sql:ConnectionString"] = SqlString,
        });

        var before = section.Get<Dictionary<string, ConnectionEntry>>()!;
        var now = ConnectionRegistry.FromSection(section, "appsettings.json", TestEngines.All);

        Assert.Equal(before.OrderBy(p => p.Key), now.OrderBy(p => p.Key));
    }

    [Fact]
    public void A_missing_file_fails_loudly_and_names_the_path()
    {
        var path = Path.Combine(_dir, "absent.json");

        var ex = Assert.Throws<FileNotFoundException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void Bad_json_fails_loudly_with_the_line_and_without_the_text()
    {
        var path = WriteFile($$"""
            { "Connections": {
                "pg": { "Engine": "Postgres", "ConnectionString": "{{PgString}}" } x
            """);

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("not valid JSON", ex.Message);
        Assert.Contains(path, ex.Message);
        Assert.Contains("line 2", ex.Message);
        Assert.DoesNotContain("marker-7f3a", ex.Message);
    }

    [Fact]
    public void A_parse_error_inside_a_password_does_not_quote_it_anywhere_in_the_exception()
    {
        // \q is not a JSON escape, so the parser stops on the q inside the password.
        var path = WriteFile(Connections(""" "pg": { "Engine": "Postgres", "ConnectionString": "Password=se\qret" } """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Null(ex.InnerException);
        Assert.Contains("line 1", ex.Message);
        Assert.DoesNotContain("'q'", ex.ToString());
    }

    [Fact]
    public void An_empty_file_fails_loudly()
    {
        var path = WriteFile("");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void A_file_without_a_connections_section_fails_loudly()
    {
        var path = WriteFile("""{ "Other": { "a": 1 } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("'Connections'", ex.Message);
        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void An_empty_connections_section_fails_loudly()
    {
        var path = WriteFile("""{ "Connections": { } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("'Connections'", ex.Message);
    }

    [Fact]
    public void A_connection_without_an_engine_fails_loudly_instead_of_becoming_postgres()
    {
        var path = WriteFile(Connections($$""" "sql": { "ConnectionString": "{{SqlString}}" } """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("'sql'", ex.Message);
        Assert.Contains("no Engine", ex.Message);
        Assert.DoesNotContain("marker-7f3a", ex.Message);
    }

    [Theory]
    [InlineData("Oracle")]
    [InlineData("1")]
    public void An_unknown_engine_fails_loudly_and_lists_the_known_ones(string engine)
    {
        var path = WriteFile(Connections($$""" "x": { "Engine": "{{engine}}", "ConnectionString": "{{PgString}}" } """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("unknown Engine", ex.Message);
        Assert.Contains("Postgres, SqlServer, Snowflake", ex.Message);
        Assert.DoesNotContain("marker-7f3a", ex.Message);
    }

    [Theory]
    [InlineData("""{ "Engine": "Postgres" }""")]
    [InlineData("""{ "Engine": "Postgres", "ConnectionString": "  " }""")]
    [InlineData("\"just a string\"")]
    public void A_connection_without_a_connection_string_fails_loudly(string entry)
    {
        var path = WriteFile(Connections($""" "x": {entry} """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path, TestEngines.All));

        Assert.Contains("'x'", ex.Message);
    }

    [Fact]
    public void The_appsettings_source_reports_its_name()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => ConnectionRegistry.FromSection(InMemory(new()), "appsettings.json", TestEngines.All));

        Assert.Contains("appsettings.json", ex.Message);
    }

    // --- Load: appsettings.json plus the picked file, merged by alias (Max, 2026-12-01 20:24) ---

    private static IConfigurationSection Appsettings(params (string Alias, string Engine, string ConnectionString)[] entries) =>
        InMemory(entries.SelectMany(e => new[]
        {
            KeyValuePair.Create<string, string?>($"Connections:{e.Alias}:Engine", e.Engine),
            KeyValuePair.Create<string, string?>($"Connections:{e.Alias}:ConnectionString", e.ConnectionString),
        }).ToDictionary());

    [Fact]
    public void Load_merges_appsettings_and_the_file_by_alias()
    {
        var file = WriteFile(Connections($$""" "sql": { "Engine": "SqlServer", "ConnectionString": "{{SqlString}}" } """));

        var set = ConnectionRegistry.Load(Appsettings(("pg", "Postgres", PgString)), file, TestEngines.All);

        Assert.Equal(["pg", "sql"], set.Connections.Keys.Order());
        Assert.Equal(PostgresEngine.Name, set.Connections["pg"].Engine);
        Assert.Equal(SqlString, set.Connections["sql"].ConnectionString);
        Assert.Equal((1, 1), (set.FromAppsettings, set.FromFile));
        Assert.Empty(set.Replaced);
    }

    [Fact]
    public void Load_lets_the_file_win_on_the_same_alias_and_reports_it()
    {
        var file = WriteFile(Connections($$""" "DB": { "Engine": "SqlServer", "ConnectionString": "{{SqlString}}" } """));

        var set = ConnectionRegistry.Load(Appsettings(("db", "Postgres", PgString)), file, TestEngines.All);

        var only = Assert.Single(set.Connections);
        Assert.Equal(SqlServerEngine.Name, only.Value.Engine);
        Assert.Equal(SqlString, only.Value.ConnectionString);
        Assert.Equal(["DB"], set.Replaced);
    }

    [Fact]
    public void Load_with_empty_appsettings_takes_the_file_alone()
    {
        var file = WriteFile(Connections($$""" "pg": { "Engine": "Postgres", "ConnectionString": "{{PgString}}" } """));

        var set = ConnectionRegistry.Load(InMemory(new()), file, TestEngines.All);

        Assert.Equal(["pg"], set.Connections.Keys);
    }

    [Fact]
    public void Load_without_a_file_takes_appsettings_alone_as_before()
    {
        var set = ConnectionRegistry.Load(Appsettings(("pg", "Postgres", PgString)), connectionsFile: null, TestEngines.All);

        Assert.Equal(["pg"], set.Connections.Keys);
        Assert.Equal((1, 0), (set.FromAppsettings, set.FromFile));
    }

    [Fact]
    public void Load_with_no_connections_anywhere_starts_empty_so_a_new_extension_can_start()
    {
        var set = ConnectionRegistry.Load(InMemory(new()), connectionsFile: null, TestEngines.All);

        Assert.Empty(set.Connections);
    }

    [Fact]
    public void Load_still_fails_on_an_incomplete_appsettings_connection_even_with_a_good_file()
    {
        var file = WriteFile(Connections($$""" "pg": { "Engine": "Postgres", "ConnectionString": "{{PgString}}" } """));
        var appsettings = InMemory(new() { ["Connections:sql:ConnectionString"] = SqlString });

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.Load(appsettings, file, TestEngines.All));

        Assert.Contains("'sql' in appsettings.json has no Engine", ex.Message);
        Assert.DoesNotContain("marker-7f3a", ex.Message);
    }

    [Fact]
    public void Load_still_fails_when_the_picked_file_is_missing_or_has_no_connections()
    {
        Assert.Throws<FileNotFoundException>(
            () => ConnectionRegistry.Load(Appsettings(("pg", "Postgres", PgString)), Path.Combine(_dir, "absent.json"), TestEngines.All));

        var empty = WriteFile("""{ "Connections": { } }""");
        Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.Load(Appsettings(("pg", "Postgres", PgString)), empty, TestEngines.All));
    }

    [Fact]
    public void The_package_appsettings_has_no_connections_and_routes_logs_away_from_stdout()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "package-appsettings.json");
        var root = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        Assert.False(root.GetSection("Connections").GetChildren().Any());
        Assert.Equal("Verbose", root["Serilog:WriteTo:0:Args:standardErrorFromLevel"]);
        Assert.Equal("Console", root["Serilog:WriteTo:0:Name"]);
    }

    private static IConfigurationSection InMemory(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Connections");
}
