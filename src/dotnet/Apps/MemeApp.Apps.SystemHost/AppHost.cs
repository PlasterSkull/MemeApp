using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var server = builder.AddDotnetProject("memeapp-apps-serverhost", "../MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj");
if (builder.ExecutionContext.IsRunMode && builder.Environment.IsDevelopment())
{
    var storage = builder.AddSeaweedFS("seaweedfs").WithS3().WithDataVolume();
    server.WithReference(storage).WaitFor(storage);
}
else
{
    server.WithReference(builder.AddConnectionString("seaweedfs"));
}

// No backend reference or tunnel yet: the native shell has no API client.
var nativeHost = builder.AddMauiProject("memeapp-native", "../MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj");
if (OperatingSystem.IsWindows())
    nativeHost.AddWindowsDevice();
nativeHost.AddAndroidEmulator();

builder.Build().Run();
