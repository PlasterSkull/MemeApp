# DI and Module Registration

## ModulesKeeper

All modules wired via `ModulesKeeper` in `MemeApp.Common`.
Topological sort + cycle detection handle ordering automatically.
Never manually order module registration calls.

Three-phase lifecycle — call in this order:

```csharp
var fusionBuilder = builder.Services.AddFusion();
var keeper = ModulesKeeper.Create<AppRootModule>(
    builder,
    builder.Services,
    builder.Configuration,
    builder.Environment,
    fusionBuilder);

await keeper
    .ExecutePreActionsAsync()
    .ConfigureAwait(false);
keeper.ApplyServicesConfiguration();

var host = builder.Build();

await keeper
    .ExecutePostActionsAsync(host.Services)
    .ConfigureAwait(false);
await host
    .RunAsync()
    .ConfigureAwait(false);
```

Modules override virtual methods on `ConfigurationModule` to participate in each phase:

```csharp
public override void ConfigureServices(ModuleContext context)
{
    context.Services.AddSingleton<IMailSender, MailSender>();
}

public override Task ExecutePreActionsAsync(ModuleContext context, CancellationToken cancellationToken) =>
    Task.CompletedTask;

public override Task ExecutePostActionsAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken) =>
    Task.CompletedTask;
```

## Rules

- No `new` on services — always registered and resolved via DI
- Prefer `AddSingleton` for stateless services, `AddScoped` for per-request state
- Fusion services registered via `fusion.AddService<TInterface, TImpl>()`
