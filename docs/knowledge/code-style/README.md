# Code Style

| File | Contents |
|------|----------|
| [formatting.md](formatting.md) | Braces, indentation, expression bodies, var, line endings |
| [naming.md](naming.md) | Types, interfaces, DTOs, methods, fields, locals |
| [file-namespace.md](file-namespace.md) | File-scoped namespaces, one type per file, folder matching |
| [di-modules.md](di-modules.md) | DI registration, Configure class, AddModules |
| [fusion/README.md](fusion/README.md) | Fusion-specific coding patterns |
| [async.md](async.md) | async/await, CancellationToken, Task vs ValueTask |
| [blazor-ui.md](blazor-ui.md) | Blazor components, MudBlazor, Fusion integration |
| [strongly-typed-id.md](strongly-typed-id.md) | StronglyTypedId — declaration, IsNone, where to use |
| [testing.md](testing.md) | Test structure, naming, what to test |

## Checking changes

The root `.editorconfig` provides built-in editor and .NET formatting preferences,
but does not express every project convention. For example, method-chain and
argument wrapping still require human review against `formatting.md`.

For a focused, non-mutating whitespace check, substitute the affected project
and paths (paths are relative to the working directory):

```powershell
dotnet format whitespace path/to/project.csproj --no-restore --verify-no-changes --include path/to/changed.cs
```

The project must be loadable in the local SDK environment; restore dependencies
first if needed and permitted. A successful scoped check is not evidence that
the whole repository or every style rule passes. Review the output and diff;
do not apply solution-wide formatting or make this a blocking CI gate without
first validating its scope and existing baseline.
