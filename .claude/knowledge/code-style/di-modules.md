# DI and Module Registration

## ModulesKeeper

All modules wired via `ModulesKeeper` in `MemeApp.Common`.
Topological sort + cycle detection handle ordering automatically.
Never manually order module registration calls.

Three-phase lifecycle — call in this order:

```csharp
var fusionBuilder = services.AddFusion();
var keeper = ModulesKeeper.Create<AppRootModule>(services, configuration, hostEnvironment, fusionBuilder);

await keeper.ExecutePreActionsAsync();      // before DI registration
keeper.ApplyServicesConfiguration();        // DI registration

var host = builder.Build();

await keeper.ExecutePostActionsAsync(host.Services);  // after IServiceProvider built
await host.RunAsync();
```

Modules override virtual methods on `AppModule` to participate in each phase:

```csharp
public override void ConfigureServices(ModuleContext context) { ... }
public override Task ExecutePreActionsAsync(ModuleContext context, CancellationToken cancellationToken) { ... }
public override Task ExecutePostActionsAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken) { ... }
```

## Rules

- No `new` on services — always registered and resolved via DI
- Prefer `AddSingleton` for stateless services, `AddScoped` for per-request state
- Fusion services registered via `fusion.AddService<TInterface, TImpl>()`
