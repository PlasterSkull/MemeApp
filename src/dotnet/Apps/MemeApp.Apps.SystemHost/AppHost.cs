var builder = DistributedApplication.CreateBuilder(args);

// Starting this resource creates a PostgreSQL container and database.
// Do not start it without separate approval of the database lifecycle.
var usersDatabase = builder
    .AddPostgres("postgres")
    .AddDatabase("users");
// Starting AppHost also starts this Redis resource; no persistence is configured.
var cache = builder.AddRedis("cache");

builder
    .AddDotnetProject("memeapp-apps-serverhost", "../MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj")
    .WithReference(usersDatabase)
    .WithReference(cache);

// No backend reference or tunnel yet: the native shell has no API client.
var nativeHost = builder.AddMauiProject("memeapp-native", "../MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj");
if (OperatingSystem.IsWindows())
{
    nativeHost.AddWindowsDevice();
}
nativeHost.AddAndroidEmulator();

builder.Build().Run();
