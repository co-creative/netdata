# The agent skill

The `netdata` skill teaches a coding agent to use Net.Code.ADONet: the call for each task, the rules to follow, and the fix for each error. A skill is a Markdown file that an agent loads by itself when a task matches its description, so nobody has to point it to the documentation. Its text is the page [For agents](FOR_AGENTS.md), with links that work outside this site.

## Claude Code

Add the repository as a plugin marketplace and install the plugin:

```text
/plugin marketplace add co-creative/netdata
/plugin install netdata@netdata
```

## Other agents

Download [SKILL.md](https://raw.githubusercontent.com/co-creative/netdata/master/plugins/netdata/skills/netdata/SKILL.md) and save it in the repository where the agent works, for example with GitHub Copilot as `.github/skills/netdata/SKILL.md`:

```bash
curl --create-dirs -o .github/skills/netdata/SKILL.md https://raw.githubusercontent.com/co-creative/netdata/master/plugins/netdata/skills/netdata/SKILL.md
```

An agent without support for skills can read the same text at [FOR_AGENTS.md](https://co-creative.github.io/netdata/FOR_AGENTS.md), and find every other page through [llms.txt](https://co-creative.github.io/netdata/llms.txt).

The NuGet package also contains the text, as `AGENTS.md`.

## The skill or the MCP server

The skill tells an agent how to write the code. [The netsql MCP server](MCP.md) gives it tools to call while it works. They complement each other: install both when the agent does both.
