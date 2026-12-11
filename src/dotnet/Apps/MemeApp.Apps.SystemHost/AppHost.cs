var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("memeapp-apps-serverhost", "../MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj");

// No backend reference or tunnel yet: the native shell has no API client.
var nativeHost = builder.AddMauiProject("memeapp-native", "../MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj");
if (OperatingSystem.IsWindows())
    nativeHost.AddWindowsDevice();
nativeHost.AddAndroidEmulator();

builder.Build().Run();
