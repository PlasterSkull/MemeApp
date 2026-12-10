# OpenSpec in MemeApp

The project uses the OpenSpec 2.3.0 core workflow with project-local
OpenCode skills. `AGENTS.md` and the relevant `docs/knowledge/` indexes provide project guidance.

OpenCode V2 loads `AGENTS.md` in preference to `CLAUDE.md` in the same directory.
Domain skills are native project skills in `.opencode/skills/`; OpenSpec's
generated skills remain in the supported `.agents/skills/` compatibility source.
V2 does not enforce the generated `allowed-tools` frontmatter: permissions are
controlled by OpenCode configuration. Claude Code users no longer receive a
project `CLAUDE.md` or project-local Claude skills; use `AGENTS.md` and the
native skills where supported. The existing `.claude/settings.local.json` is
user configuration and is intentionally unchanged.

## Setup

Node.js >= 22.20.0 is required. From the repository root, run `npm ci`.
To make the local CLI available to OpenCode's shell commands, add
`node_modules/.bin` to the process PATH before launching OpenCode:

```powershell
npm.cmd ci
$env:PATH = "$(Join-Path (Get-Location) 'node_modules/.bin');$env:PATH"
opencode
```

On Unix: `export PATH="$PWD/node_modules/.bin:$PATH"` before `opencode`.
If OpenCode is already running, its service may not inherit a newly changed
terminal PATH; make the pinned `openspec` executable available to the service,
or run CLI commands using `npm exec -- openspec ...` instead.

## Workflow

Use the discovered OpenCode skills `@openspec-explore`,
`@openspec-propose`, `@openspec-apply-change`, `@openspec-update-change`,
`@openspec-sync-specs`, and `@openspec-archive-change`, or ask for them by
name. For example, ask `@openspec-propose client-library-search` to plan a
change; review the proposal before implementation. OpenCode V2 documents
`@skill-id` invocation; slash-menu behavior depends on the client.

Changes live directly under `openspec/changes/<name>/`. Use `client-`, `server-`,
or `infrastructure-` prefixes for single-category change names. A cross-cutting
change uses a descriptive flat name and identifies all relevant categories in
its proposal. Do not wrap changes in category directories: OpenSpec 2.3.0
reports the wrapper as "not a change" and cannot discover the nested change.

Main capability specs use category directories, for example
`openspec/specs/client/gallery/spec.md`, `openspec/specs/server/search/spec.md`,
or `openspec/specs/infrastructure/cache/spec.md`. A delta mirrors the capability
path inside a flat change, for example
`openspec/changes/client-gallery-update/specs/client/gallery/spec.md`.
When adding a capability, give its delta a meaningful `## Purpose` section:
otherwise archive creates a placeholder purpose that fails strict validation.
For an existing capability, update its main purpose directly if needed;
archive does not replace it from a delta. Empty directories are intentionally
placeholders, not claims about existing behavior.

Check discovery and validation with:

```powershell
npm.cmd exec -- openspec list --json
npm.cmd exec -- openspec list --specs --json
npm.cmd exec -- openspec validate --all --strict
```

When upgrading, update the exact npm version and lockfile together; preview
generated-file changes with `npm exec -- openspec update --dry-run` before
running `npm exec -- openspec update`. Review the plan for changes outside
the project and for existing customizations; avoid global-scope migration.
The installed workflow skills are generated files; place project guidance in
`openspec/config.yaml`, not inside those skills.

References: [OpenSpec setup](https://openspec.dev/docs/setup),
[OpenSpec CLI](https://openspec.dev/docs/cli), and
[OpenCode V2 skill discovery](https://opencode.ai/docs/skills).
