# dbmcp

[![CI](https://github.com/mkonstan/db-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/mkonstan/db-mcp/actions/workflows/ci.yml)

A self-contained **stdio** MCP server for multi-engine database introspection and query execution. Supports **SQL Server**, **PostgreSQL** and **Snowflake** via named connections; each engine is its own package ([docs/ENGINES.md](docs/ENGINES.md)). stdio transport only (`WithStdioServerTransport()`) — no HTTP, REST, or web surface.

## Tools

| Tool | Purpose |
|------|---------|
| `list_connections` | Show configured connections (alias, engine, database). Call first. |
| `list_schemas` | List schemas in a database |
| `list_tables` | List tables and views with approximate row counts |
| `describe_table` | Columns, primary keys, indexes, foreign keys for a table |
| `execute_query` | Read-only SELECT. Returns `{ "query": "<sql>", "results": [ { "fields": [{ "name", "type" }], "rows": [...], "row_count": N } ] }` — `results` is always an array (a command can return multiple result sets; read `results[0].rows`), `fields[].type` is the database's native, engine-specific type name (depends on the DB — e.g. SQL Server `int`, PostgreSQL `int4`), NULL cells are JSON `null`. No row cap — bound with `TOP`/`LIMIT`; ~43s timeout |
| `execute_nonquery` | DDL/DML (CREATE/INSERT/UPDATE/DELETE/ALTER/DROP); optional `batchSeparator` + `useTransaction` |
| `execute_script` | Execute a `.sql` file (transactional by default); optional `batchSeparator` + `useTransaction` |

`batchSeparator` splits the input on lines equal to a token (e.g. `GO`) and runs each batch in order; `useTransaction` (default `true`) wraps all batches in one transaction (atomic) versus committing per batch. `execute_nonquery` and `execute_script` report write effects (`affected_rows` / committed / rolled back) and do not return SELECT result sets — use `execute_query` for reads.

## Configure connections

Connections live under `Connections` in `DbMcp.Server/appsettings.json`. The repo ships a single placeholder (`tempdb-sql`) — replace it with your own. Each entry needs an `Engine` (`Postgres`, `SqlServer` or `Snowflake`) and a `ConnectionString`:

```json
"Connections": {
  "my-pg":  { "Engine": "Postgres",  "ConnectionString": "Host=localhost;Database=mydb;Username=user;Password=..." },
  "my-sql": { "Engine": "SqlServer", "ConnectionString": "Server=localhost;Database=mydb;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;" }
}
```

Keep real credentials out of source control — use `appsettings.Development.json` (gitignored) or environment-specific overrides for anything sensitive.

### A connections file of your own

Every install path below can also read your connections from a separate JSON file, passed as `--connections <file>`. Its connections are added to those in `appsettings.json`; where an alias appears in both, the file wins. Keep this file outside any repository, since it holds your credentials:

```json
{
  "Connections": {
    "my-sql": { "Engine": "SqlServer", "ConnectionString": "Server=localhost;Database=mydb;Trusted_Connection=True;TrustServerCertificate=True;" }
  }
}
```

A missing file, bad JSON or an incomplete connection stops the server with a message saying what to fix. With no connections at all, the server still starts, and every tool replies with how to configure them.

## Install

Four ways, all running the same server. Pick the one that matches your client.

| Path | For | Needs |
|------|-----|-------|
| Claude Code plugin | Claude Code | .NET 10 runtime |
| .NET tool (`dnx`) | any MCP client, Windows, macOS or Linux | .NET 10 runtime |
| Claude Desktop extension (`.mcpb`) | Claude Desktop on Windows | nothing |
| Standalone exe | any MCP client on Windows | nothing |

### Claude Code plugin

```
/plugin marketplace add mkonstan/db-mcp
/plugin install dbmcp@dbmcp
```

When you enable it, Claude Code asks for **Connections file**: pick your connections file, or leave it empty. The plugin starts the server with `dotnet tool execute DbMcp.Server`, so the first start downloads the package from NuGet.

### .NET tool (`dnx`)

Point your MCP client at the tool. It runs without a permanent install:

```json
{ "mcpServers": { "dbmcp": { "command": "dnx", "args": ["--yes", "DbMcp.Server", "--", "--connections", "/path/to/connections.json"] } } }
```

On Windows, a client that cannot start `dnx.cmd` can use `"command": "dotnet"` with `"args": ["tool", "execute", "--yes", "DbMcp.Server", "--", "--connections", "C:/path/to/connections.json"]`. To build the package yourself: `dotnet pack DbMcp.Server -c Release -p:DbMcpTool=true -o artifacts/tool-feed`, then add `--source artifacts/tool-feed`.

### Claude Desktop extension (`.mcpb`)

Download `dbmcp-<version>.mcpb` from the release and open it. Claude Desktop installs it and asks for the connections file in the extension's settings. To build it yourself, run `pack-mcpb.ps1` (it writes to `artifacts/`).

### Standalone exe

See [Build & publish](#build--publish) and [Register with a client](#register-with-a-client). Add `--connections <file>` to the command's arguments to use a connections file.

## Build & publish

```
dotnet build db-mcp.sln
dotnet publish DbMcp.Server -c Release    # → publish/
```

The publish output is a self-contained Windows x64 folder (deliberately not single-file — Serilog discovers sinks by scanning on-disk assemblies). Run `publish/DbMcp.Server.exe`.

## Register with a client

The published folder is self-installing. Run **`register.bat` from inside the folder** — it backs up each Claude Desktop config first, then merges `dbmcp` in without clobbering other servers. The folder can be named anything and live anywhere: the scripts anchor to their own location and register the exe's real path.

```
register.bat      REM add dbmcp to every Claude Desktop config on this machine
unregister.bat    REM remove it
```

Or register manually by pointing the client at the absolute path of the published exe:

```json
{ "mcpServers": { "dbmcp": { "command": "C:/path/to/DbMcp.Server.exe" } } }
```

Prefer the published exe over `dotnet run` — `dotnet run` build output can pollute stdout and break the JSON-RPC handshake.

## stdout is the protocol

In a stdio MCP server, **stdout carries the JSON-RPC frame**. ALL logging goes to **stderr** and `publish/logs/` — never stdout. Two stdout-pollution vectors are closed in `Program.cs`: Serilog's Console sink is routed to stderr (`standardErrorFromLevel: Verbose`), and the default `ConsoleLoggerProvider` is removed via `builder.Logging.ClearProviders()`. Do not re-add a stdout log sink or the default console logger.

## Design notes

- **Engines:** a driver-free `DbMcp.Core` plus one package per engine, registered in `Program.cs` with `AddEngine`; a new engine is its package plus one line. See [docs/ENGINES.md](docs/ENGINES.md).
- **Magic-free:** no row cap, no query rewriting, no result truncation. `execute_query` returns whatever the query produced, bounded only by a wall-clock command timeout (default 43s). Bound large queries yourself with `TOP`/`LIMIT`.
- **Resilience:** retry is off by default; a Polly timeout is staggered just outside the command timeout so the database engine cancels the query first and raises a normal timeout error.
- **SQL Server local dev:** connection strings use `Encrypt=False` by default — adjust for your environment.
