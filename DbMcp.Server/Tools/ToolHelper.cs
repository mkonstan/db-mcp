using DbMcp.Data.Services;
using ModelContextProtocol;

namespace DbMcp.Server.Tools;

internal static class ToolHelper
{
    /// <summary>What a tool answers while no connection is configured: what to do and what the file must hold,
    /// so the model calling the tool can tell the user exactly how to fix it.</summary>
    public const string NoConnectionsGuidance =
        "No database connections have been configured. "
        + "To fix: in Claude Desktop open Settings > Extensions > Database MCP > Configure, pick a connections file, "
        + "save, then restart the extension (outside Claude Desktop, start the server with --connections <file>, "
        + "or add the connections to the appsettings.json next to the server). "
        + "The connections file is JSON in the same shape as appsettings.json: "
        + "{ \"Connections\": { \"<alias>\": { \"Engine\": \"SqlServer\", \"Postgres\" or \"Snowflake\", \"ConnectionString\": \"<connection string>\" } } }. "
        + "A Snowflake connection string looks like: account=<account>;user=<user>;password=<password>;db=<database>;schema=<schema>;warehouse=<warehouse>. "
        + "Each alias becomes a connection name for the tools; add as many as needed. "
        + "An existing db-mcp appsettings.json can be picked as it is: only its Connections section is read.";

    public static async Task<string> RunAsync(Func<Task<string>> body)
    {
        try
        {
            return await body();
        }
        catch (NoConnectionsException)
        {
            throw new McpException(NoConnectionsGuidance);
        }
        catch (McpException)
        {
            // Already a protocol-layer exception with a curated message — rethrow as-is.
            throw;
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }
        catch (Exception ex)
        {
            // Q2 (2026-04-22): surface the real exception message instead of letting the MCP
            // SDK default-wrap this into a generic "An error occurred invoking '<tool>'" string.
            // For DbMcp's debug-focused workflow, the actual DB error (e.g., SQL error 207
            // "Invalid column name 'permaticker'", Postgres 42703 "column does not exist") IS
            // the diagnosis. Hiding it behind a generic wrapper forces Edan to read server logs
            // to see what actually failed. The inner exception is preserved for stack-trace
            // visibility server-side.
            throw new McpException(ex.Message, ex);
        }
    }
}
