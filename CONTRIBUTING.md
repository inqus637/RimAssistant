# Contributing to RimAssistant

Thanks for your interest in improving RimAssistant! This document explains how to build
the project, the workflow we expect from contributions, and the architectural boundaries
every change must respect.

## Building

Prerequisites:

- [.NET SDK 8.0+](https://dotnet.microsoft.com/download) (`dotnet` on `PATH`)
- Git with submodule support

```bash
# 1. Clone with the ModAgent submodule (it is required by the build)
git clone --recursive https://github.com/inqus637/RimAssistant.git
cd RimAssistant

# 2. Build the mod (net472) — Release output lands in 1.6/Assemblies/
dotnet build Source/RimAssistant.csproj -c Release --nologo

# 3. Run the unit test suite (net8.0, xunit)
dotnet test Source/RimAssistant.Tests/RimAssistant.Tests.csproj -c Release --nologo
```

Gotchas:

- Always pass the **full path** to `Source/RimAssistant.Tests/RimAssistant.Tests.csproj`
  to `dotnet test`. Running `dotnet test` inside `Source/` without the full csproj path
  only performs a restore, prints nothing, and exits with `0` without running any test.
- Do not deploy `1.6/Assemblies/*.dll` into a running game: overwrite them only while
  RimWorld is closed.

## Workflow

1. Fork the repository and create a **topic branch** from `main`
   (e.g. `feat/harvest-tool`, `fix/zone-teardown`).
2. Land your work as a series of small, focused commits following
   [Conventional Commits](https://www.conventionalcommits.org/):
   `feat:`, `fix:`, `refactor:`, `test:`, `docs:`, `chore:` with an optional scope,
   e.g. `feat(tools): add harvest readiness tool`.
3. Open a **pull request** against `main` and fill in the PR template
   (`.github/PULL_REQUEST_TEMPLATE.md`): what changed, why, and how it was tested.
4. A maintainer will **review** the PR. Address review comments in additional commits
   on the same branch.
5. PRs are landed as **merge commits** (no squash), so the per-commit history above
   stays visible in `main`.

Before opening a PR, make sure both gates pass locally:

```bash
dotnet build Source/RimAssistant.csproj -c Release --nologo
dotnet test Source/RimAssistant.Tests/RimAssistant.Tests.csproj -c Release --nologo
```

## Module boundaries

These rules are enforced in review; please read them before touching code.

### Threads and `Verse.*`

- `HttpClient`, serialization, and the agent loop run on background threads only.
- Every call into `Verse.*` / `RimWorld.*` goes through
  `Source/Core/MainThreadDispatcher.cs` (`EnqueueAsync`). Direct `Verse.*` usage from
  background code is a bug. RPC failure precedence is defined by `RpcCallPolicy`
  (`Cancelled` > `Abandoned` > `Timeout`).

### Tests

- The test project (`Source/RimAssistant.Tests`, `net8.0`) links only **pure helper**
  source files via explicit `<Compile Include>` items.
- Linked files must not reference `Verse.*`, `RimWorld.*`, or `UnityEngine.*` types.
  If a helper needs game state, split the pure logic out first.

### Tools

- Every agent tool implements `ITool` and is registered in `ToolRegistry`
  (`Source/Tools/`, cheats in `Source/Tools/Cheats/`).
- Tool arguments are parsed through `ToolArgs` (`TryGetInt`, validated rectangle
  helpers); raw `JToken.Value<int>()` in tools is forbidden.
- Cheat tools stay hidden unless cheats are enabled; destructive tools default to
  `dry_run`. A tool failure is reported as `success: true` with `data.tool_ok: false`,
  never as a transport error.

### HTTP contract

- The local HTTP API answers with the envelope `{success, data, errors, timestamp}`
  serialized in **snake_case**; the `data` key is always present and nested `null`
  values are omitted.
- Both `http://localhost:{port}/` and `http://127.0.0.1:{port}/` prefixes are served;
  there is no CORS, foreign `Origin` headers are rejected with `403`, and request
  bodies are capped at 1 MB of strict UTF-8.

## Questions

Open an issue using one of the templates if something is unclear. We appreciate bug
reports with a reproducible colony state and a `Player.log` excerpt.