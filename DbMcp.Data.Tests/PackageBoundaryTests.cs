using System.Reflection;
using DbMcp.Core.Services;
using DbMcp.Data.PostgreSql;
using DbMcp.Data.Snowflake;
using DbMcp.Data.SqlServer;

namespace DbMcp.Data.Tests;

/// <summary>Pins the package split: Core holds no database driver, and each engine package holds only its own.</summary>
/// <remarks>Why a test: a driver reference slipping into Core would quietly make every user download every driver and
/// would bring back the switch that a fourth engine has to edit. The compiler only records an assembly reference
/// when code uses it, so this catches real use, not a stray package line.</remarks>
public class PackageBoundaryTests
{
    private static readonly string[] Drivers = ["Microsoft.Data.SqlClient", "Npgsql", "Snowflake.Data"];

    private static string[] DriversReferencedBy(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(Drivers.Contains).Order().ToArray();

    [Fact]
    public void Core_references_no_database_driver() =>
        Assert.Empty(DriversReferencedBy(typeof(DatabaseService).Assembly));

    /// <remarks>The assembly check above misses a driver Core restores but never calls (an unused or transitive
    /// package). Core's lock file lists every package it resolves, direct or transitive (GPT review, 2026-12-02).</remarks>
    [Fact]
    public void Core_restores_no_database_driver_even_transitively()
    {
        var lockFile = File.ReadAllText(Path.Combine(SolutionDirectory(), "DbMcp.Core", "packages.lock.json"));

        Assert.All(Drivers, driver => Assert.DoesNotContain($"\"{driver}\"", lockFile, StringComparison.OrdinalIgnoreCase));
    }

    private static string SolutionDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "db-mcp.sln"))) return dir.FullName;
        throw new InvalidOperationException("db-mcp.sln not found above " + AppContext.BaseDirectory);
    }

    [Theory]
    [InlineData(typeof(SqlServerEngine), "Microsoft.Data.SqlClient")]
    [InlineData(typeof(PostgresEngine), "Npgsql")]
    [InlineData(typeof(SnowflakeEngine), "Snowflake.Data")]
    public void Each_engine_package_references_only_its_own_driver(Type engine, string driver) =>
        Assert.Equal([driver], DriversReferencedBy(engine.Assembly));
}
