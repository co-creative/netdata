<!-- Generated from docs/MCP.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# The netsql MCP server

`netsql mcp` runs an [MCP](https://modelcontextprotocol.io) server on standard input and output. It gives a coding agent the facts of your database while it writes SQL: the tables and columns, and the parameters and result columns of a query. The agent does not have to guess, and does not get your data: no tool runs SQL or returns rows.

The server is a part of the [netsql command](CLI.md); [install that](CLI.md#install) first.

## Tools

| Tool | Result |
|---|---|
| `db_schema` | The tables and views that match `tables` (patterns with `*`), as [`netsql schema`](CLI.md#schema) writes them. With more than 50 matches: only the names, with a note to ask again. |
| `db_describe` | The parameters and result columns of `sql`, as [`netsql describe --json`](CLI.md#describe). |
| `db_record` | The C# record that reads the result of `sql`, as [`netsql record`](CLI.md#record). |
| `db_check` | The problems in the SQL of your project, as [`netsql check --json`](CLI.md#check). Only when you start the server with `--project`. |

Each tool is marked read-only. A mistake in the SQL comes back as a tool error with the database's message, so the agent can correct it.

## Configure a host

Put the connection string in an environment variable of your machine, and name that variable in the configuration. Then you can check the configuration in.

For Claude Code, `.mcp.json` in the repository:

```json
{
  "mcpServers": {
    "netsql": {
      "command": "netsql",
      "args": ["mcp", "--provider", "sqlserver", "--connection-env", "SHOP_READER", "--project", "src/Shop"]
    }
  }
}
```

Other clients use the same command and arguments, some in another file. If a client does not pass your environment on to the server, set the variable in the client's own user settings, not in a file you check in.

## What the agent can and cannot do

- **You choose the database.** The connection and the provider are fixed when the server starts. No tool takes or returns a connection string, a server name or the name of a variable.
- **SQL is analysed, not run**, as described in [What it does with your SQL](CLI.md#what-it-does-with-your-sql). Use a login that can only read all the same.
- **An agent with a shell can do more than these tools.** The command [`netsql query`](CLI.md#query) runs SQL, and is not one of the tools. An agent that may run commands can still use it, when the connection string is in the environment of its shell. The login decides what it can do then.
- **`db_check` checks only the project you named**, and evaluates its build files, as `dotnet build` does. An agent that may edit the project can change those files. Leave `--project` out if the agent must not run code.
- **Names, view columns and messages come from the database.** They could contain text that is meant to steer an agent. The server tells the agent that they are data, but cannot prevent it from reading them.
