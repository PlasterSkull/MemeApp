using System.Xml.Linq;
using MemeApp.Apps.UI.Core.App;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

var xaml = XDocument.Load("src/dotnet/Apps/MemeApp.Apps.NativeHost/MainPage.xaml");
var webView = xaml.Descendants().Single(x => x.Name.LocalName == "BlazorWebView");
Require(webView.Descendants().Single(x => x.Name.LocalName == "RootComponent")
    .Attribute("ComponentType")?.Value == "{x:Type shared:AppRouter}", "Native root does not mount the shared router.");

var nav = new TestNavigation();
var services = new ServiceCollection().AddLogging();
services.AddSingleton<NavigationManager>(nav);
services.AddSingleton<IJSRuntime, NoJs>();
services.AddSingleton<INavigationInterception, NoNavigationInterception>();
services.AddSingleton<IScrollToLocationHash, NoScroll>();
using var sp = services.BuildServiceProvider();
await using var renderer = new HtmlRenderer(sp, sp.GetRequiredService<ILoggerFactory>());
await renderer.Dispatcher.InvokeAsync(async () =>
{
    var root = await renderer.RenderComponentAsync<AppRouter>();
    Require(root.ToHtmlString().Contains("Registration and private libraries are not available yet"), "Home did not render shared shell.");
    nav.Go("/not-found");
    Require(root.ToHtmlString().Contains("not found", StringComparison.OrdinalIgnoreCase), "Shared not-found route did not render.");
    nav.Go("/");
    Require(root.ToHtmlString().Contains("Registration and private libraries are not available yet"), "Returning home failed.");
});
Console.WriteLine("PASS: native root mounts the actual shared router; no backend behavior tested.");

sealed class TestNavigation : NavigationManager
{
    public TestNavigation() => Initialize("https://0.0.0.0/", "https://0.0.0.0/");
    public void Go(string path) { Uri = ToAbsoluteUri(path).ToString(); NotifyLocationChanged(false); }
    protected override void NavigateToCore(string uri, bool forceLoad) => Go(uri);
}

sealed class NoJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(T)!);
}

sealed class NoNavigationInterception : INavigationInterception
{
    public Task EnableNavigationInterceptionAsync() => Task.CompletedTask;
}

sealed class NoScroll : IScrollToLocationHash
{
    public Task RefreshScrollPositionForHash(string hash) => Task.CompletedTask;
}
