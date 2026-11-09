# RimAssistant

Colony AI assistant for **RimWorld 1.6**, powered by an external LLM agent.

RimAssistant connects a local or remote LLM server (llama.cpp, vLLM, or any
OpenAI-compatible API) to your colony. Talk to the agent in the in-game chat,
let it inspect and manage the colony through a suite of tools, or run it
fully autonomously in the background. A local HTTP API exposes the same
agent to external integrations.

## Features

- **In-game chat window** (hotkey `F12`, configurable) with tool-call
  visualisation, conversation management, and markdown rendering.
- **Colony tool suite** — 60+ tools covering colony overview, pawns, zones,
  construction planning, farming, power, research, bills, stockpiles, and
  more. Destructive actions default to `dry_run`.
- **Autonomous mode** — an infinite background monitoring loop with smart
  context compaction; closing the chat does not stop the agent.
- **Rule-based automations** — colony goals (e.g. "keep 300 food in storage")
  maintained by a rule engine without any LLM calls; data persists in saves.
- **Agent knowledge base** — editable playbooks (farming, defense, winter
  prep, research path, …) indexed into the agent context.
- **Local HTTP API** — snake_case JSON envelope contract on a configurable
  port (default `8766`), for external tools and scripts.
- **Safety first** — cheat tools are gated behind `EnableCheats`; `kill`,
  `load`, `quit`, and `console` commands are forbidden permanently; knowledge
  writes require explicit confirmation.

## Configuration

All settings live in the mod settings dialog (Mod Settings → RimAssistant):

| Setting | Default | Description |
|---|---|---|
| LLM base URL | `http://localhost:8090/v1` | Any OpenAI-compatible endpoint |
| LLM model | `qwen4-35b-a3b` | Must match `GET /v1/models` of your server |
| API key | *(empty)* | Sent as `Authorization: Bearer` |
| Thinking level | `off` | `none/low/medium/high` reasoning effort |
| Chat hotkey | `F12` | Opens the chat window |
| HTTP API port | `8766` | Local HTTP API for integrations |
| `EnableDevTools` / `EnableCheats` / `AgentKnowledgeEnabled` | off | Opt-in for dev/cheat/knowledge surfaces |

## Installation

1. Download the latest release (or clone this repository).
2. Copy the `RimAssistant` folder into your RimWorld `Mods` directory.
3. Enable the mod in the in-game mod launcher and start a new game or load
   an existing one.

## Building from source

Requires .NET SDK and the [`ModAgent`](https://github.com/inqus637/ModAgent)
submodule (agent loop and LLM transport):

```bash
git clone --recursive <this-repo-url>
cd RimAssistant
dotnet build Source/RimAssistant.csproj -c Release   # outputs to 1.6/Assemblies/
dotnet test Source/RimAssistant.Tests/RimAssistant.Tests.csproj -c Release
```

## Project layout

| Path | Contents |
|---|---|
| `Source/Core/` | Main-thread dispatcher, HTTP API, conversation store, journal |
| `Source/Agent/` | Agent loop, context assembly, budgets, autonomous mode |
| `Source/Tools/` | Colony tool suite (+ cheat-gated tools) |
| `Source/Automations/` | Rule-based automations engine |
| `Source/Construction/` | Construction planning and validation |
| `Source/Knowledge/` | Agent playbooks (markdown) |
| `Source/UI/` | Chat window, automations UI, editors |
| `tests/` | Live-run acceptance suite |

## License

[MIT](LICENSE)