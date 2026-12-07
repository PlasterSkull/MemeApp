using System.Text;
using System.Xml.Linq;
using MemeApp.Apps.Mobile;
using MemeApp.Apps.Mobile.Components;
using MemeApp.Demo.Contracts;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

var xaml = XDocument.Load("src/dotnet/Apps/MemeApp.Apps.Mobile/MainPage.xaml");
var webView = xaml.Descendants().Single(x => x.Name.LocalName == "LocalMediaWebView");
Require(webView.Descendants().Single(x => x.Name.LocalName == "RootComponent")
    .Attribute("ComponentType")?.Value == "{x:Type components:Routes}", "Mobile root does not mount its router.");
Require(typeof(LocalMediaWebView).GetMethod(nameof(LocalMediaWebView.CreateFileProvider))?.DeclaringType
    == typeof(LocalMediaWebView), "Media file provider override missing.");

// Resolve the real production registration without invoking the loopback service.
var production = new ServiceCollection().AddLogging();
MauiProgram.AddDemoServices(production);
using (var provider = production.BuildServiceProvider())
    Require(provider.GetRequiredService<IDemoLibrary>() is not null, "Demo client is not registered.");

// Render the real mobile router and compiled pages with synthetic services, never a server or account.
var nav = new TestNavigation();
var services = new ServiceCollection().AddLogging();
services.AddSingleton<NavigationManager>(nav);
services.AddSingleton<IJSRuntime, NoJs>();
services.AddSingleton<INavigationInterception, NoNavigationInterception>();
services.AddSingleton<IScrollToLocationHash, NoScroll>();
services.AddSingleton<IDemoLibrary, FakeLibrary>();
using var sp = services.BuildServiceProvider();
await using var renderer = new HtmlRenderer(sp, sp.GetRequiredService<ILoggerFactory>());
await renderer.Dispatcher.InvokeAsync(async () =>
{
    var root = await renderer.RenderComponentAsync<Routes>();
    Require(root.ToHtmlString().Contains("локальная демоверсия"), "Home did not render.");
    nav.Go("/prototype");
    Require(root.ToHtmlString().Contains("Небезопасный тест офлайн"), "Prototype did not render.");
    nav.Go("/shared");
    Require(root.ToHtmlString().Contains("Registration and private libraries are not available yet"), "Shared shell did not render.");
    Require(root.ToHtmlString().Contains("href=\"/\""), "Shared shell has no return link.");
    nav.Go("/");
    Require(root.ToHtmlString().Contains("локальная демоверсия"), "Returning home failed.");
});

var directory = Path.Combine(Path.GetTempPath(), "memeapp-media-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var id = new string('a', 64);
    File.WriteAllText(Path.Combine(directory, id), "synthetic");
    PrototypeMediaProvider.Open(directory);
    var path = PrototypeMediaProvider.Register(id, "image/png");
    var media = new PrototypeMediaProvider().GetFileInfo(path);
    Require(media.Exists && media.PhysicalPath is null, "Registered media missing or exposes path.");
    using var reader = new StreamReader(media.CreateReadStream(), Encoding.UTF8);
    Require(reader.ReadToEnd() == "synthetic", "Media bytes differ.");
    PrototypeMediaProvider.Close();
    Require(!new PrototypeMediaProvider().GetFileInfo(path).Exists, "Closed media still reachable.");
}
finally
{
    PrototypeMediaProvider.Close();
    Directory.Delete(directory, recursive: true);
}
Console.WriteLine("PASS: real mobile router navigation with fake DI, production demo DI resolution, synthetic media provider.");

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

sealed class FakeLibrary : IDemoLibrary
{
    public Task<string[]> List(CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<string>());
    public Task Add(string name, string contentType, string base64, string tags, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> UpdateTags(int index, string expectedHash, string tags, CancellationToken cancellationToken = default) => Task.FromResult(false);
}
