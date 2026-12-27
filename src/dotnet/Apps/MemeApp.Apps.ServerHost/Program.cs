using ActualLab.Fusion;
using MemeApp.Apps.ServerHost;
using MemeApp.Apps.ServerHost.LocalAccount;
using MemeApp.Common.HostModule;

if (Environment.GetEnvironmentVariable("MEMEAPP_LOCAL_ACCOUNT_MODE") == "1")
{
    await LocalAccountBootstrap.RunAsync().ConfigureAwait(false);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents();

// Compose infrastructure only; account commands are not exposed by this host.
var modules = builder.Configuration.GetConnectionString("seaweedfs") is null
    ? CreateModules<ServerInfrastructureModule>()
    : CreateModules<ServerStorageInfrastructureModule>();
await modules
    .ExecutePreActionsAsync()
    .ConfigureAwait(false);
modules.ApplyServicesConfiguration();
var app = builder.Build();
await modules
    .ExecutePostActionsAsync(app.Services)
    .ConfigureAwait(false);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAntiforgery();
app.MapStaticAssets();
app
    .MapRazorComponents<ServerRootComponent>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(MemeApp.Apps.UI.Core.App.AppModule).Assembly)
    .Add(endpoint =>
    {
        if (endpoint is RouteEndpointBuilder route &&
            route.RoutePattern.RawText == "/__local_account")
        {
            endpoint.Metadata.Add(new SuppressMatchingMetadata());
        }
    });

app.Run();

ModulesKeeper CreateModules<TRoot>() where TRoot : ConfigurationModule =>
    ModulesKeeper.Create<TRoot>(
        builder,
        builder.Services,
        builder.Configuration,
        builder.Environment,
        builder.Services.AddFusion());
