using DbMcp.Data.Configuration;
using DbMcp.Server;
using Microsoft.Extensions.Configuration;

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

        var connections = ConnectionRegistry.FromFile(path);

        Assert.Equal(2, connections.Count);
        Assert.Equal(DatabaseEngine.Postgres, connections["pg"].Engine);
        Assert.Equal(PgString, connections["pg"].ConnectionString);
        Assert.Equal(DatabaseEngine.SqlServer, connections["sql"].Engine);
        Assert.Equal(SqlString, connections["sql"].ConnectionString);
    }

    [Fact]
    public void The_engine_name_ignores_letter_case_like_the_binder_did()
    {
        var path = WriteFile(Connections($$""" "pg": { "Engine": "postgres", "ConnectionString": "{{PgString}}" } """));

        Assert.Equal(DatabaseEngine.Postgres, ConnectionRegistry.FromFile(path)["pg"].Engine);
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
        var now = ConnectionRegistry.FromSection(section, "appsettings.json");

        Assert.Equal(before.OrderBy(p => p.Key), now.OrderBy(p => p.Key));
    }

    [Fact]
    public void A_missing_file_fails_loudly_and_names_the_path()
    {
        var path = Path.Combine(_dir, "absent.json");

        var ex = Assert.Throws<FileNotFoundException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void Bad_json_fails_loudly_with_the_line_and_without_the_text()
    {
        var path = WriteFile($$"""
            { "Connections": {
                "pg": { "Engine": "Postgres", "ConnectionString": "{{PgString}}" } x
            """);

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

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

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Null(ex.InnerException);
        Assert.Contains("line 1", ex.Message);
        Assert.DoesNotContain("'q'", ex.ToString());
    }

    [Fact]
    public void An_empty_file_fails_loudly()
    {
        var path = WriteFile("");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void A_file_without_a_connections_section_fails_loudly()
    {
        var path = WriteFile("""{ "Other": { "a": 1 } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains("'Connections'", ex.Message);
        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public void An_empty_connections_section_fails_loudly()
    {
        var path = WriteFile("""{ "Connections": { } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains("'Connections'", ex.Message);
    }

    [Fact]
    public void A_connection_without_an_engine_fails_loudly_instead_of_becoming_postgres()
    {
        var path = WriteFile(Connections($$""" "sql": { "ConnectionString": "{{SqlString}}" } """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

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

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains("unknown Engine", ex.Message);
        Assert.Contains("Postgres, SqlServer", ex.Message);
        Assert.DoesNotContain("marker-7f3a", ex.Message);
    }

    [Theory]
    [InlineData("""{ "Engine": "Postgres" }""")]
    [InlineData("""{ "Engine": "Postgres", "ConnectionString": "  " }""")]
    [InlineData("\"just a string\"")]
    public void A_connection_without_a_connection_string_fails_loudly(string entry)
    {
        var path = WriteFile(Connections($""" "x": {entry} """));

        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionRegistry.FromFile(path));

        Assert.Contains("'x'", ex.Message);
    }

    [Fact]
    public void The_appsettings_source_reports_its_name()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => ConnectionRegistry.FromSection(InMemory(new()), "appsettings.json"));

        Assert.Contains("appsettings.json", ex.Message);
    }

    private static IConfigurationSection InMemory(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Connections");
}
