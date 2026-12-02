using System.Data.Common;
using DbMcp.Core.Configuration;
using DbMcp.Core.Engines;
using DbMcp.Core.Services;
using DbMcp.Data.PostgreSql;
using DbMcp.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Polly;

namespace DbMcp.Data.Tests;

/// <summary>Engines register under their own name, DataGateway's way (Max, 2026-12-02 00:26).</summary>
public class EngineRegistryTests
{
    [Fact]
    public void A_second_engine_with_the_same_name_is_refused_in_any_letter_case()
    {
        var engines = new EngineRegistry().AddEngine(new PostgresEngine());

        var ex = Assert.Throws<ArgumentException>(() => engines.AddEngine(new FakeEngine("POSTGRES")));

        Assert.Contains("already registered", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_engine_without_a_name_is_refused(string name) =>
        Assert.Throws<ArgumentException>(() => new EngineRegistry().AddEngine(new FakeEngine(name)));

    [Theory]
    [InlineData(" Fake ")]
    [InlineData("Fake ")]
    public void An_engine_name_with_spaces_around_it_is_refused(string name)
    {
        var ex = Assert.Throws<ArgumentException>(() => new EngineRegistry().AddEngine(new FakeEngine(name)));

        Assert.Contains("must not start or end with spaces", ex.Message);
    }

    [Fact]
    public void A_fourth_engine_is_read_from_config_and_listed_with_its_own_spelling()
    {
        var engines = TestEngines.All.AddEngine(new FakeEngine("Fake"));
        var connections = ConnectionRegistry.FromSection(Section(("f", " fAKE ", "fake")), "appsettings.json", engines);
        var svc = new DatabaseService(connections, engines, NullLogger<DatabaseService>.Instance,
            new ResilienceSettings(), new DatabaseSettings());

        Assert.Equal("Fake", connections["f"].Engine);
        Assert.Equal("Fake", Assert.Single(svc.ListConnections())["engine"]);
    }

    [Fact]
    public void An_unknown_engine_names_the_source_alias_and_registered_engines_but_not_the_connection_string()
    {
        var engines = new EngineRegistry().AddEngine(new FakeEngine("Fake")).AddEngine(new FakeEngine("Other"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ConnectionRegistry.FromSection(Section(("x", "Oracle", "Secret=marker123")), "picked.json", engines));

        Assert.Contains("'x' in picked.json has unknown Engine 'Oracle' (one of: Fake, Other)", ex.Message);
        Assert.DoesNotContain("marker123", ex.Message);
    }

    private static IConfigurationSection Section(params (string Alias, string Engine, string ConnectionString)[] entries) =>
        new ConfigurationBuilder().AddInMemoryCollection(entries.SelectMany(e => new[]
        {
            new KeyValuePair<string, string?>($"Connections:{e.Alias}:Engine", e.Engine),
            new KeyValuePair<string, string?>($"Connections:{e.Alias}:ConnectionString", e.ConnectionString)
        })).Build().GetSection("Connections");

    [Theory]
    [InlineData("Postgres")]
    [InlineData("postgres")]
    [InlineData(" POSTGRES ")]
    public void A_name_finds_its_engine_ignoring_case_and_spaces(string written)
    {
        Assert.True(TestEngines.All.TryGet(written, out var engine));
        Assert.Equal(PostgresEngine.Name, engine.Name);
    }

    [Fact]
    public void The_known_names_are_listed_in_registration_order() =>
        Assert.Equal("Postgres, SqlServer, Snowflake", TestEngines.All.Names);

    [Fact]
    public void A_connection_keeps_the_engines_own_spelling_whatever_the_config_wrote()
    {
        var section = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Connections:pg:Engine"] = "postgres",
                ["Connections:pg:ConnectionString"] = "Host=x;Database=d"
            })
            .Build().GetSection("Connections");

        var connections = ConnectionRegistry.FromSection(section, "appsettings.json", TestEngines.All);

        Assert.Equal("Postgres", connections["pg"].Engine);
    }

    [Fact]
    public void A_fourth_engine_needs_only_its_registration_line()
    {
        var engines = TestEngines.All.AddEngine(new FakeEngine("Fake"));
        var svc = new DatabaseService(
            new() { ["f"] = new ConnectionEntry { Engine = "Fake", ConnectionString = "fake" } },
            engines, NullLogger<DatabaseService>.Instance, new ResilienceSettings(), new DatabaseSettings());

        var only = Assert.Single(svc.ListConnections());

        Assert.Equal("Fake", only["engine"]);
        Assert.Equal("fake-db", only["database"]);
        Assert.Equal("fake dialect", only["dialect"]);
    }

    [Fact]
    public void A_connection_naming_an_unregistered_engine_stops_the_service() =>
        Assert.Throws<ArgumentException>(() => new DatabaseService(
            new() { ["x"] = new ConnectionEntry { Engine = "Oracle", ConnectionString = "x" } },
            TestEngines.All, NullLogger<DatabaseService>.Instance, new ResilienceSettings(), new DatabaseSettings()));

    /// <summary>An engine that exists only here: proves Core needs no edit for a new one.</summary>
    private sealed class FakeEngine(string name) : IDbEngine
    {
        public string Name => name;
        public string Dialect => "fake dialect";
        public string DatabaseName(string connectionString) => "fake-db";
        public DbConnection CreateConnection(string connectionString) => throw new NotSupportedException();
        public string ListSchemasSql => "";
        public string ListTablesSql(string? schema) => "";
        public string DescribeTableSql(string table, string? schema) => "";
        public string PrimaryKeysSql(string table, string? schema) => "";
        public string IndexesSql(string table, string? schema) => "";
        public string ForeignKeysSql(string table, string? schema) => "";
        public ResiliencePipeline BuildResiliencePipeline(ResilienceSettings resilience, DatabaseSettings database, ILogger logger) =>
            ResiliencePipeline.Empty;
    }
}
