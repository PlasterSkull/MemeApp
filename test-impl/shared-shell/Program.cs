using System.Net;
using System.Reflection;
using MemeApp.Apps.UI.Core.App;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

var routes = typeof(AppRouter).Assembly.GetTypes()
    .SelectMany(t => t.GetCustomAttributes<RouteAttribute>().Select(a => a.Template))
    .OrderBy(x => x)
    .ToArray();
Require(routes.SequenceEqual(new[] { "/", "/not-found" }), "Unexpected shared routes: " + string.Join(", ", routes));

var services = new ServiceCollection()
    .AddScoped<IExternalBrowser, FakeBrowser>()
    .AddScoped<BrowserLaunch>()
    .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
using var scopeA = services.CreateScope();
using var scopeB = services.CreateScope();
var browserA = (FakeBrowser)scopeA.ServiceProvider.GetRequiredService<IExternalBrowser>();
var browserB = (FakeBrowser)scopeB.ServiceProvider.GetRequiredService<IExternalBrowser>();
Require(!ReferenceEquals(browserA, browserB), "Scoped adapters leaked across scopes.");
var launcher = scopeA.ServiceProvider.GetRequiredService<BrowserLaunch>();
var syntheticUrl = new Uri("https://example.invalid/");
Require(!await launcher.TryOpenAsync(syntheticUrl), "False launch was not reported.");
browserA.Throw = true;
Require(!await launcher.TryOpenAsync(syntheticUrl), "Exception was not reported as failure.");
Require(browserA.Calls == 2 && browserB.Calls == 0, "Scoped calls leaked.");

if (args.Length != 1 || !Uri.TryCreate(args[0], UriKind.Absolute, out var baseUri)
    || baseUri.Host != "127.0.0.1" || baseUri.Scheme != "http")
    throw new ArgumentException("Supply only the owned isolated loopback host URL.");
using var client = new HttpClient { BaseAddress = baseUri };
foreach (var path in new[] { "/", "/not-found" })
{
    for (var i = 0; i < 2; i++)
    {
        var response = await client.GetAsync(path);
        Require(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode}");
        var html = await response.Content.ReadAsStringAsync();
        Require(html.Contains("_framework/blazor.web"), $"{path}: missing local Blazor script.");
        Require(!html.Contains("fonts.googleapis.com"), $"{path}: external font.");
    }
}
foreach (var path in new[] { "/private", "/prototype", "/api/private", "/no-such-route" })
{
    var response = await client.GetAsync(path);
    Require(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {response.StatusCode}");
}
Console.WriteLine("PASS: shared route inventory, synthetic scoped browser failure, HTTP direct and repeat GET, unavailable routes.");

sealed class FakeBrowser : IExternalBrowser
{
    public bool Throw { get; set; }
    public int Calls { get; private set; }

    public Task<bool> OpenAsync(Uri uri)
    {
        Calls++;
        if (Throw)
            throw new InvalidOperationException("Synthetic failure");
        return Task.FromResult(false);
    }
}
