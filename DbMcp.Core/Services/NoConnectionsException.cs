namespace DbMcp.Core.Services;

/// <summary>A tool was called while no connection is configured.</summary>
/// <remarks>The server catches this and answers with how to configure connections; the data layer does not
/// know how the server is installed (extension settings, --connections, appsettings.json), so it carries no
/// advice of its own.</remarks>
public sealed class NoConnectionsException() : InvalidOperationException("No database connections are configured.");
