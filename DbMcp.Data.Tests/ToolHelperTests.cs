using DbMcp.Core.Services;
using DbMcp.Server.Tools;
using ModelContextProtocol;

namespace DbMcp.Data.Tests;

public class ToolHelperTests
{
    [Fact]
    public async Task No_connections_becomes_guidance_on_where_to_configure_and_what_the_file_holds()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ToolHelper.RunAsync(() => throw new NoConnectionsException()));

        Assert.Contains("No database connections have been configured", ex.Message);
        Assert.Contains("Settings > Extensions > Database MCP > Configure", ex.Message);
        Assert.Contains("--connections <file>", ex.Message);
        Assert.Contains("\"Connections\"", ex.Message);
        Assert.Contains("\"Engine\": \"SqlServer\", \"Postgres\" or \"Snowflake\"", ex.Message);
        Assert.Contains("\"ConnectionString\"", ex.Message);
    }
}
