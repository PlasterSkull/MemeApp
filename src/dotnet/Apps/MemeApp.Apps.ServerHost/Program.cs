using ActualLab.Fusion;
using MemeApp.Apps.ServerHost;
using MemeApp.Common.HostModule;

var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents();

// Only mail and cache are enabled here, not the full server module graph.
var modules = ModulesKeeper.Create<ServerInfrastructureModule>(
    builder,
    builder.Services,
    builder.Configuration,
    builder.Environment,
    builder.Services.AddFusion());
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
    .AddAdditionalAssemblies(typeof(MemeApp.Apps.UI.Core.App.AppModule).Assembly);

app.Run();
