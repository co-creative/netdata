# The agent skill

The `netdata` skill teaches a coding agent to use Net.Code.ADONet: the call for each task, the rules to follow, and the fix for each error. A skill is a Markdown file that an agent loads by itself when a task matches its description, so nobody has to point it to the documentation. Its text is the page [For agents](FOR_AGENTS.md), with links that work outside this site.

## Claude Code

Add the [co-creative plugin marketplace](https://github.com/co-creative/plugins), which has the skills of all co-creative libraries, and install the plugin:

```text
/plugin marketplace add co-creative/plugins
/plugin install netdata@co-creative
```

This installs the skill for you, in every project.

## In a project, for any agent

[APM](https://microsoft.github.io/apm/) installs the skill in a repository, for everyone who works there and for Claude Code, Codex, GitHub Copilot and OpenCode. Run it at the root of the repository and name the agents you use:

```bash
apm install co-creative/netdata/plugins/netdata/skills/netdata --target claude,codex,copilot,opencode
```

Commit the files it writes. `apm.lock.yaml` records the version; `apm update` gets a newer one.

## By hand

Download [SKILL.md](https://raw.githubusercontent.com/co-creative/netdata/master/plugins/netdata/skills/netdata/SKILL.md) and save it in the repository where the agent works, for example with GitHub Copilot as `.github/skills/netdata/SKILL.md`:

```bash
curl --create-dirs -o .github/skills/netdata/SKILL.md https://raw.githubusercontent.com/co-creative/netdata/master/plugins/netdata/skills/netdata/SKILL.md
```

An agent without support for skills can read the same text at [FOR_AGENTS.md](https://co-creative.github.io/netdata/FOR_AGENTS.md), and find every other page through [llms.txt](https://co-creative.github.io/netdata/llms.txt).

The NuGet package also contains the text, as `AGENTS.md`.

## The skill or the MCP server

The skill tells an agent how to write the code. [The netsql MCP server](MCP.md) gives it tools to call while it works. They complement each other: install both when the agent does both.
