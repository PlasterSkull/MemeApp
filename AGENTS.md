# Project instructions

## Project

MemeApp is a personal meme library — a system for collecting, organizing, and sorting memes.
Supported media types: **Photo** (static images), **Video** (mp4/webm), **Gif** (animated).
Targets two platforms: **Web** (Blazor) and **Mobile** (MAUI with Blazor).

## Build Commands

```powershell
dotnet build          # Build the solution
dotnet restore        # Restore NuGet packages
dotnet clean          # Clean build outputs
```

The solution file is `MemeApp.slnx` (modern format). The repository also contains `tests/` and `test-impl/`.

## Knowledge Base

| Context | Index | When to load |
|---------|-------|--------------|
| Business domain, product goals | `docs/knowledge/project/README.md` | Discussing features, domain model, product decisions |
| Solution structure, layers, libraries, packages | `docs/knowledge/architecture/README.md` | Adding projects, wiring dependencies, choosing libraries |
| Naming, formatting, patterns | `docs/knowledge/code-style/README.md` | Writing or reviewing any C# code |

See `openspec/README.md` for the project planning workflow. Project domain skills are discovered from `.opencode/skills/`.
