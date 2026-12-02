# How the engine packages are laid out

db-mcp reaches each kind of database through an *engine*. Each engine lives in its own package, and the server
lists the engines it offers in one place.

```mermaid
graph LR
  Server[DbMcp.Server<br/>stdio host, tools, installer] --> Core[DbMcp.Core<br/>engine contract, EngineRegistry,<br/>DatabaseService, batch splitter, config]
  Server --> SQL[DbMcp.Data.SqlServer<br/>Microsoft.Data.SqlClient]
  Server --> PG[DbMcp.Data.PostgreSql<br/>Npgsql]
  Server --> SF[DbMcp.Data.Snowflake<br/>Snowflake.Data]
  SQL --> Core
  PG --> Core
  SF --> Core
```

## The projects

| Project | Holds | Depends on |
|---|---|---|
| `DbMcp.Core` | `IDbEngine` (the engine contract), `EngineRegistry`, `DatabaseService` (runs every tool's query), the batch splitter, the result envelope, the config types | Dapper, Polly, logging abstractions. **No database driver.** |
| `DbMcp.Data.SqlServer` | `SqlServerEngine` | Core, Microsoft.Data.SqlClient |
| `DbMcp.Data.PostgreSql` | `PostgresEngine` | Core, Npgsql |
| `DbMcp.Data.Snowflake` | `SnowflakeEngine` | Core, Snowflake.Data |
| `DbMcp.Server` | The MCP tools, the stdio host, `ConnectionRegistry` (reads `Connections`), the `-register` installer | Core and the three engines |
| `DbMcp.Data.Tests` | All tests, including the package-boundary and registry tests | Everything above |

Core never sees a driver, so a change to one engine cannot break another. `PackageBoundaryTests` enforces this:
it fails if Core references or restores a driver, or if an engine package uses any driver besides its own.

## What an engine owns

An engine implements `IDbEngine` and owns everything that is particular to its database:

- **`Name`**: what a connection writes in `"Engine"` and what `list_connections` reports (`SqlServer`, `Postgres`,
  `Snowflake`). It is declared as `public const string Name`, so code can refer to it without an instance.
- **`Dialect`**: the description `list_connections` shows with each connection, saying which SQL to write (for
  example TOP vs LIMIT, and how identifiers are quoted and cased).
- **`DatabaseName`**: reads the database name out of a connection string, using that driver's own key.
- **`CreateConnection`** and the catalog SQL behind `list_schemas`, `list_tables` and `describe_table`.
- **`BuildResiliencePipeline`**: the timeout, plus retry for that driver's transient errors.

## Registration

`DbMcp.Server/Program.cs` builds the registry before it reads any connection:

```csharp
var engines = new EngineRegistry()
    .AddEngine(new PostgresEngine())
    .AddEngine(new SqlServerEngine())
    .AddEngine(new SnowflakeEngine());
```

Lookup ignores case and the spaces around a name, so `"Engine": "postgres"` still finds `Postgres`. A connection
always keeps the engine's own spelling.

Mistakes stop the server at startup:

- `AddEngine` refuses a blank name, a name with spaces around it, and a name that is already registered in any
  letter case.
- A connection with no `Engine`, or with an engine that is not registered, is refused. The message names the
  connection, the file it came from and the registered engines. It never quotes the connection string.

## Adding a fourth engine

1. Create `DbMcp.Data.<Engine>`. It references `DbMcp.Core` and its driver, and nothing else. Add the driver's
   version to `Directory.Packages.props`.
2. Implement `IDbEngine`, with a `public const string Name` and a `Dialect` text.
3. Reference the project from `DbMcp.Server` and add one line in `Program.cs`: `.AddEngine(new <Engine>Engine())`.
4. Add the driver to `PackageBoundaryTests.Drivers`, and add a row to that test's per-engine theory.

Core does not change. `EngineRegistryTests` shows this with a fake fourth engine that is registered with a single
line and served end to end.
