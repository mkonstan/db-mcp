using System.Text.Json;
using DbMcp.Data.Configuration;
using Microsoft.Extensions.Configuration;

namespace DbMcp.Server;

/// <summary>Builds the alias-to-connection map the server serves, from the <c>Connections</c> section of
/// appsettings.json or of the file named by <c>--connections</c>.</summary>
/// <remarks>
/// <para>
/// One reader for both sources, so a connection means the same thing wherever it is written. Every problem
/// stops the server at boot with a message naming the source and the alias: a server whose every tool call
/// fails is harder to diagnose than one that refuses to start.
/// </para>
/// <para>
/// WHY not the configuration binder alone (what the server used before): it gives an entry without
/// <c>Engine</c> the enum's first value, so a SQL Server connection missing that key silently became
/// Postgres. Here a missing or unknown engine is an error.
/// </para>
/// <para>
/// Messages never contain a connection string, nor any text from a file that does not parse (only its line
/// and position): they reach stderr and the startup log, and connection strings hold passwords.
/// </para>
/// </remarks>
public static class ConnectionRegistry
{
    private const string SectionName = "Connections";

    /// <summary>Reads the connections from a JSON file shaped like appsettings.json: <c>{ "Connections": { alias: { Engine, ConnectionString } } }</c>.</summary>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidOperationException">The file is not valid JSON, or a connection in it is incomplete.</exception>
    public static Dictionary<string, ConnectionEntry> FromFile(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Connections file not found: {path}", path);

        IConfigurationRoot root;
        try
        {
            root = new ConfigurationBuilder().AddJsonFile(path, optional: false, reloadOnChange: false).Build();
        }
        catch (InvalidDataException ex)
        {
            // Not chained: the parser's own message quotes the character it stopped at, which can sit
            // inside a password, and the fatal log prints the whole exception chain.
            throw new InvalidOperationException($"Connections file is not valid JSON: {path}{Where(ex)}");
        }

        return FromSection(root.GetSection(SectionName), path);
    }

    /// <summary>The connections the server serves: those in appsettings.json plus those in the picked
    /// connections file, merged by alias.</summary>
    /// <remarks>
    /// <para>
    /// The extension package ships a clean appsettings.json whose <c>Connections</c> section is normally empty;
    /// the user's own connections live in a file outside the package, which Claude Desktop replaces on every
    /// extension update (Max, 2026-12-01 20:22). So here, unlike <see cref="FromSection"/>, an empty or missing
    /// appsettings section is fine, as long as the two sources together give at least one connection.
    /// </para>
    /// <para>
    /// The same alias in both: the file wins, as later .NET configuration sources override earlier ones, and
    /// the alias is reported in <see cref="ConnectionSet.Replaced"/> so the startup log can name it.
    /// </para>
    /// </remarks>
    /// <param name="appsettings">The <c>Connections</c> section of appsettings.json.</param>
    /// <param name="connectionsFile">The picked connections file, or <see langword="null"/> when none was picked.</param>
    /// <exception cref="FileNotFoundException">The picked file does not exist.</exception>
    /// <exception cref="InvalidOperationException">A connection is incomplete, the picked file is not valid JSON or has
    /// no connections, or neither source has any connection.</exception>
    public static ConnectionSet Load(IConfigurationSection appsettings, string? connectionsFile)
    {
        var fromAppsettings = appsettings.GetChildren().Any()
            ? FromSection(appsettings, AppsettingsName)
            : [];
        var fromFile = connectionsFile is null ? [] : FromFile(connectionsFile);

        if (fromAppsettings.Count == 0 && fromFile.Count == 0)
            throw new InvalidOperationException(
                $"No connections configured: {AppsettingsName} has none and no connections file was given. "
                + "Pick a connections file in the extension's settings, or start the server with --connections <file>.");

        // Configuration keys ignore case, so aliases that differ only in case are the same alias.
        var merged = new Dictionary<string, ConnectionEntry>(fromAppsettings, StringComparer.OrdinalIgnoreCase);
        var replaced = new List<string>();
        foreach (var (alias, entry) in fromFile)
        {
            if (merged.Remove(alias)) replaced.Add(alias);
            merged[alias] = entry;
        }

        return new ConnectionSet(new Dictionary<string, ConnectionEntry>(merged), fromAppsettings.Count, fromFile.Count, replaced);
    }

    private const string AppsettingsName = "appsettings.json";

    /// <summary>Reads the connections from a configuration section (the <c>Connections</c> section of appsettings.json).</summary>
    /// <param name="section">The <c>Connections</c> section.</param>
    /// <param name="source">Where the section came from, for error messages.</param>
    /// <exception cref="InvalidOperationException">The section is missing or empty, or a connection in it is incomplete.</exception>
    public static Dictionary<string, ConnectionEntry> FromSection(IConfigurationSection section, string source)
    {
        if (!section.Exists())
            throw new InvalidOperationException($"No '{SectionName}' section found in {source}.");
        var aliases = section.GetChildren().ToList();
        if (aliases.Count == 0)
            throw new InvalidOperationException($"At least one connection must be configured in '{SectionName}' ({source}).");

        var connections = new Dictionary<string, ConnectionEntry>();
        foreach (var alias in aliases)
            connections[alias.Key] = Entry(alias, source);
        return connections;
    }

    /// <summary>One connection, with its engine and connection string both present.</summary>
    private static ConnectionEntry Entry(IConfigurationSection alias, string source)
    {
        var engineText = alias["Engine"];
        if (string.IsNullOrWhiteSpace(engineText))
            throw new InvalidOperationException($"Connection '{alias.Key}' in {source} has no Engine (one of: {EngineNames}).");

        // Names only: Enum.TryParse would also take "0" or "1" and map a typo'd number to an engine.
        var engineName = Enum.GetNames<DatabaseEngine>()
            .FirstOrDefault(name => name.Equals(engineText.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Connection '{alias.Key}' in {source} has unknown Engine '{engineText}' (one of: {EngineNames}).");

        var connectionString = alias["ConnectionString"];
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection '{alias.Key}' in {source} has no ConnectionString.");

        return new ConnectionEntry { Engine = Enum.Parse<DatabaseEngine>(engineName), ConnectionString = connectionString };
    }

    /// <summary>The merged connections, with where they came from, for the startup log.</summary>
    /// <param name="Connections">Alias to connection, after the merge.</param>
    /// <param name="FromAppsettings">How many came from appsettings.json.</param>
    /// <param name="FromFile">How many came from the picked file.</param>
    /// <param name="Replaced">Aliases in both sources, where the file's connection replaced appsettings.json's.</param>
    public sealed record ConnectionSet(
        Dictionary<string, ConnectionEntry> Connections, int FromAppsettings, int FromFile, IReadOnlyList<string> Replaced);

    private static string EngineNames => string.Join(", ", Enum.GetNames<DatabaseEngine>());

    /// <summary>The line and position of a JSON syntax error, when the parser reported one; never the text around it.</summary>
    private static string Where(Exception ex)
    {
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
            if (inner is JsonException { LineNumber: { } line, BytePositionInLine: { } position })
                return $" (line {line + 1}, position {position + 1})";
        return "";
    }
}
