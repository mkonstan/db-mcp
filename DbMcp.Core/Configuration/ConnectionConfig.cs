namespace DbMcp.Core.Configuration;

/// <summary>One configured connection: which engine serves it and how to reach the database.</summary>
public sealed record ConnectionEntry
{
    /// <summary>The engine's registered name (see <c>EngineRegistry</c>), spelled as the engine spells it once the
    /// connection has been read; config may write it in any letter case.</summary>
    public required string Engine { get; init; }

    public required string ConnectionString { get; init; }
}
