using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using MemeApp.Demo.Contracts;
using MemeApp.Demo.Server;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:35543");
// Explicit opt-in; use a dedicated directory containing disposable test data only.
var demoDirectory = Environment.GetEnvironmentVariable("MEMEAPP_DEMO_DIRECTORY");
if (!string.IsNullOrWhiteSpace(demoDirectory))
    builder.Services.AddSingleton(_ => new DemoFileStore(demoDirectory));
var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
fusion.AddWebServer();
fusion.AddService<IDemoLibrary, DemoLibrary>(RpcServiceMode.Server);
var app = builder.Build();
app.UseWebSockets();
app.MapRpcWebSocketServer();
app.Run();
