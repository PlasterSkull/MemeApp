var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("memeapp-apps-serverhost", "../MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj");

builder.Build().Run();
