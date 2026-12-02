namespace DbMcp.Core.Engines;

/// <summary>The engines a host offers, by name: the one place that decides which databases the server can reach.</summary>
/// <remarks>
/// <para>
/// Each engine package names itself (<see cref="IDbEngine.Name"/>) and the host adds one line per engine, as
/// DataGateway's <c>AddEngine</c> does, so a fourth engine is its package plus one <see cref="AddEngine"/> call.
/// The rejected alternative, an enum of engines in Core, made every new engine an edit to Core as well.
/// </para>
/// <para>
/// Names match ignoring case, so a connection written <c>"Engine": "postgres"</c> finds the engine named
/// <c>Postgres</c>, as it did when the engine was an enum.
/// </para>
/// </remarks>
public sealed class EngineRegistry
{
    private readonly Dictionary<string, IDbEngine> engines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds an engine under its own name.</summary>
    /// <exception cref="ArgumentException">The name is blank, has spaces around it, or another engine already has it.</exception>
    public EngineRegistry AddEngine(IDbEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (string.IsNullOrWhiteSpace(engine.Name))
            throw new ArgumentException("An engine's Name must contain a non-whitespace character.", nameof(engine));
        // Lookups trim what config wrote, so a name with spaces around it could never be found (GPT review 2026-12-02).
        if (engine.Name != engine.Name.Trim())
            throw new ArgumentException($"An engine's Name must not start or end with spaces: '{engine.Name}'.", nameof(engine));
        if (!engines.TryAdd(engine.Name, engine))
            throw new ArgumentException($"An engine named '{engine.Name}' is already registered.", nameof(engine));
        return this;
    }

    /// <summary>The engine with this name, ignoring case; false when none is registered.</summary>
    public bool TryGet(string name, out IDbEngine engine) => engines.TryGetValue(name.Trim(), out engine!);

    /// <summary>The registered names in registration order, for error messages ("one of: ...").</summary>
    public string Names => string.Join(", ", engines.Keys);
}
