"""Golden capture for the H2 refactor: run a fixed script of MCP calls against a DbMcp.Server build and write every
request and full reply, one JSON object per line, so two builds can be compared byte for byte.

Usage: python -I -B golden.py <DbMcp.Server.exe> <connections.json> <out.jsonl>

The connections file must define:
  golden        SQL Server (LocalDB) database DBMCP_GOLDEN, which the script creates if missing
  golden_master the same server's master database (to create DBMCP_GOLDEN)
  pg_down       a PostgreSQL connection to a port nothing listens on (error shape only)
  sf_fake       a Snowflake connection to an account that does not exist (error shape only)
The script also starts the server once with no connections, for the guidance text.

Why a script and not unit tests: the refactor moves every class; only the bytes on stdio prove a user sees no change.
"""
import json, os, queue, subprocess, sys, threading

exe, conn_file, out_path = sys.argv[1:]
here = os.path.dirname(os.path.abspath(__file__))
script_file = os.path.join(here, "fixture-script.sql")

class Server:
    """One DbMcp.Server process spoken to over stdio; every process started here ends here (F10)."""

    def __init__(self, args):
        self.p = subprocess.Popen([exe, *args], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                  creationflags=subprocess.CREATE_NO_WINDOW, text=True, encoding="utf-8")
        self.lines, self.n = queue.Queue(), 0
        # stdout read as bytes and decoded strictly, so no newline translation or decoding fallback can hide a change.
        threading.Thread(target=lambda: [self.lines.put(l.decode('utf-8')) for l in self.p.stdout.buffer], daemon=True).start()
        # stderr is the console log in the OEM code page, not UTF-8: drain it as bytes. A reader that dies on a
        # decode error stops draining, the pipe fills, and the server blocks mid-call (seen 2026-12-02 00:14).
        threading.Thread(target=lambda: [None for _ in self.p.stderr.buffer], daemon=True).start()
        self.initialize, _ = self.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                 "clientInfo": {"name": "golden", "version": "0"}})
        self.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def send(self, message):
        self.p.stdin.write(json.dumps(message) + "\n")
        self.p.stdin.flush()

    def call(self, method, params):
        """Returns the reply parsed and the exact line the server wrote."""
        self.n += 1
        self.send({"jsonrpc": "2.0", "id": self.n, "method": method, "params": params})
        while True:
            line = self.lines.get(timeout=90)
            m = json.loads(line)
            if m.get("id") == self.n:
                return m, line.rstrip("\n")

    def close(self):
        try:
            self.p.stdin.close()
        except OSError:
            pass
        try:
            self.p.wait(timeout=20)
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(self.p.pid)], capture_output=True,
                           creationflags=subprocess.CREATE_NO_WINDOW)
            self.p.wait()


SETUP = """IF OBJECT_ID('dbo.child') IS NOT NULL DROP TABLE dbo.child;
IF OBJECT_ID('dbo.item') IS NOT NULL DROP TABLE dbo.item;
GO
CREATE TABLE dbo.item (
  id int NOT NULL CONSTRAINT pk_item PRIMARY KEY,
  name varchar(20) NOT NULL,
  label nvarchar(30) NULL,
  price decimal(9,2) NULL,
  seen datetime2(0) NULL,
  active bit NOT NULL,
  ref uniqueidentifier NULL);
GO
CREATE INDEX ix_item_name ON dbo.item (name);
GO
CREATE TABLE dbo.child (
  id int NOT NULL CONSTRAINT pk_child PRIMARY KEY,
  item_id int NOT NULL CONSTRAINT fk_child_item REFERENCES dbo.item (id));
GO
INSERT INTO dbo.item VALUES
  (1, 'one', N'Één', 1.50, '2026-01-02T03:04:05', 1, '11111111-2222-3333-4444-555555555555'),
  (2, 'two', NULL, NULL, NULL, 0, NULL);
INSERT INTO dbo.child VALUES (10, 1), (11, 1);"""

CALLS = [  # (tool, arguments, must succeed)
    ("tools/list", {}, True),
    ("list_connections", {}, True),
    ("execute_nonquery", {"connection": "golden_master", "useTransaction": False,
                          "query": "IF DB_ID('DBMCP_GOLDEN') IS NULL CREATE DATABASE DBMCP_GOLDEN;"}, True),
    ("execute_nonquery", {"connection": "golden", "batchSeparator": "GO", "query": SETUP}, True),
    ("list_schemas", {"connection": "golden"}, True),
    ("list_tables", {"connection": "golden", "schema": "dbo"}, True),
    ("list_tables", {"connection": "golden"}, True),
    ("describe_table", {"connection": "golden", "table": "item", "schema": "dbo"}, True),
    ("describe_table", {"connection": "golden", "table": "child"}, True),
    ("describe_table", {"connection": "golden", "table": "no_such_table", "schema": "dbo"}, True),
    ("execute_query", {"connection": "golden", "query": "SELECT * FROM dbo.item ORDER BY id"}, True),
    ("execute_query", {"connection": "golden",
                       "query": "SELECT COUNT(*) AS n FROM dbo.child; SELECT TOP 1 name FROM dbo.item ORDER BY id"}, True),
    ("execute_query", {"connection": "golden", "query": "SELECT * FROM dbo.item WHERE 1 = 0"}, True),
    ("execute_query", {"connection": "golden", "query": "SELEC broken"}, False),
    ("execute_query", {"connection": "no_such_alias", "query": "SELECT 1"}, False),
    ("execute_query", {"connection": "golden", "query": ""}, False),
    ("execute_nonquery", {"connection": "golden", "query": "UPDATE dbo.item SET label = N'x' WHERE id = 2"}, True),
    ("execute_nonquery", {"connection": "golden", "batchSeparator": "GO", "useTransaction": True,
                          "query": "UPDATE dbo.item SET label = NULL WHERE id = 2;\nGO\nINSERT INTO dbo.child VALUES (10, 1);"}, False),
    ("execute_nonquery", {"connection": "golden", "query": "SELECT 1 AS x"}, True),
    ("execute_script", {"connection": "golden", "filePath": script_file, "batchSeparator": "GO"}, True),
    ("execute_script", {"connection": "golden", "filePath": os.path.join(here, "missing.sql")}, False),
    ("execute_query", {"connection": "golden", "query": "SELECT id, label FROM dbo.item ORDER BY id"}, True),
    ("list_schemas", {"connection": "pg_down"}, False),
    ("execute_query", {"connection": "pg_down", "query": "SELECT 1"}, False),
    ("list_tables", {"connection": "sf_fake"}, False),
]


def run(server, calls, out):
    """Writes each server reply line exactly as received (no parsing, sorting or masking: the bytes are the contract),
    and fails if a call's outcome is not the expected one, so two equally broken runs cannot match."""
    for name, args, expect_ok in calls:
        if name == "tools/list":
            reply, line = server.call("tools/list", args)
        else:
            reply, line = server.call("tools/call", {"name": name, "arguments": args})
        result = reply.get("result", {})
        ok = "result" in reply and not result.get("isError")
        # execute_nonquery reports a failed batch inside a success envelope ({"error": ...}); count that as failure.
        if ok and name.startswith("execute_") and name != "execute_query":
            ok = '"error"' not in result["content"][0]["text"][:20]
        if ok != expect_ok:
            sys.exit(f"UNEXPECTED OUTCOME: {name} {json.dumps(args)[:200]} expected {'success' if expect_ok else 'error'}: {line[:400]}")
        out.write(json.dumps({"call": name, "args": args}, ensure_ascii=False) + "\n" + line + "\n")


with open(out_path, "w", encoding="utf-8", newline="\n") as out:
    s = Server(["--connections", conn_file])
    try:
        s.initialize["result"]["serverInfo"]["version"] = "<build version>"
        out.write(json.dumps({"call": "initialize"}) + "\n" + json.dumps(s.initialize, ensure_ascii=False) + "\n")
        run(s, CALLS, out)
    finally:
        s.close()
    empty = Server(["--connections", ""])
    try:
        run(empty, [("list_connections", {}, False), ("execute_query", {"connection": "golden", "query": "SELECT 1"}, False)], out)
    finally:
        empty.close()
print("wrote", out_path)
