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

- Put application-owned service registration in a `ConfigurationModule`, not a static
  `*Registration` class or `AddMyFeature` extension. Compose modules with
  `[DependsOn<TModule>]` and `ModulesKeeper`. If a vendor integration requires
  `IHostApplicationBuilder`, call its extension on `context.HostBuilder` inside
  the module; this does not require a separate registration class.
- Define a dedicated settings class in the assembly that owns the feature.
  Bind it in the module with `services.Configure<SomeClassSettings>(configuration.GetSection(nameof(SomeClassSettings)))`;
  inject `IOptions<SomeClassSettings>` into consumers and validate required values.
  Do not duplicate vendor connection strings or credentials in feature settings.

- No `new` on services — always registered and resolved via DI
- Prefer `AddSingleton` for stateless services, `AddScoped` for per-request state
- Fusion services registered via `fusion.AddService<TInterface, TImpl>()`
