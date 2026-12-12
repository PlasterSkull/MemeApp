using System.Net;
using System.Security.Cryptography;
using ActualLab.Fusion;
using MemeApp.Common.HostModule;
using MemeApp.Apps.ServerHost;
using MemeApp.Infrastructure.MediaStorage;
using MemeApp.Apps.UI.Core.App;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

var builder = WebApplication.CreateBuilder(args);
bool synthetic = builder.Configuration["SyntheticRegistration:Enabled"] == "true";
if (!synthetic && builder.Configuration.GetConnectionString("seaweedfs") is not null)
{
    // The full server/domain graph is not active in this host yet.
    var modules = ModulesKeeper.Create<MediaStorageModule>(
        builder, builder.Services, builder.Configuration, builder.Environment, builder.Services.AddFusion());
    modules.ApplyServicesConfiguration();
}
if (synthetic)
{
    if (!builder.Environment.IsDevelopment()
        || builder.Configuration.GetSection("Kestrel:Endpoints").Exists()
        || !string.IsNullOrEmpty(builder.Configuration["urls"]))
    {
        throw new InvalidOperationException("Synthetic registration requires Development, no configured endpoints or URLs, and an ephemeral loopback listener.");
    }

    builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddAntiforgery(options =>
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.None; // Loopback HTTP; never deployed.
    });
    builder.Services.AddSingleton<SyntheticRegistrationStore>();
    builder.Services.AddScoped<HtmlRenderer>();
}


// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (synthetic)
{
    app.Use(async (context, next) =>
    {
        if (!IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None)
            || !IPAddress.IsLoopback(context.Connection.LocalIpAddress ?? IPAddress.None)
            || context.Request.Host.Value != $"127.0.0.1:{context.Connection.LocalPort}"
            || (HttpMethods.IsPost(context.Request.Method) && context.Request.Headers.Origin != $"http://127.0.0.1:{context.Connection.LocalPort}"))
        {
            context.Response.StatusCode = 403;
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        // "no-referrer" makes browser form Origin null; same-origin still sends no cross-origin referrer.
        context.Response.Headers["Referrer-Policy"] = "same-origin";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
        await next();
    });

    app.MapGet("/_synthetic", (HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store) =>
        RenderSynthetic(context, antiforgery, store, ""));

    app.MapPost("/_synthetic/request", async (HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store) =>
    {
        if (!await ValidPost(context, antiforgery))
        {
            return Results.StatusCode(403);
        }
        var form = await context.Request.ReadFormAsync();
        string session = context.Request.Cookies["synthetic-session"]!;
        return await RenderSynthetic(context, antiforgery, store, store.Request(session, form["email"].ToString()));
    }).DisableAntiforgery();

    app.MapPost("/_synthetic/complete", async (HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store) =>
    {
        if (!await ValidPost(context, antiforgery))
        {
            return Results.StatusCode(403);
        }
        var form = await context.Request.ReadFormAsync();
        string session = context.Request.Cookies["synthetic-session"]!;
        return await RenderSynthetic(context, antiforgery, store, store.Complete(session, form["email"].ToString(),
            form["code"].ToString(), form["login"].ToString(), form["password"].ToString()));
    }).DisableAntiforgery();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
if (!synthetic)
{
    app.UseHttpsRedirection();
}

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<MemeApp.Apps.ServerHost.ServerRootComponent>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(MemeApp.Apps.UI.Core.App.AppModule).Assembly);

app.Run();

static async Task<IResult> RenderSynthetic(HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store, string message)
{
    string? session = context.Request.Cookies["synthetic-session"];
    if (!SyntheticSessions.Valid(session))
    {
        session = SyntheticSessions.Issue();
        context.Response.Cookies.Append("synthetic-session", session, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = false, // Only loopback HTTP; session exists for the life of this browser.
            IsEssential = true,
            Path = "/_synthetic"
        });
    }
    string token = antiforgery.GetAndStoreTokens(context).RequestToken!;
    var renderer = context.RequestServices.GetRequiredService<HtmlRenderer>();
    var html = await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Token"] = token, ["Message"] = message, ["Mailbox"] = store.Mailbox(session!)
        });
        return (await renderer.RenderComponentAsync<SyntheticRegistrationPage>(parameters)).ToHtmlString();
    });
    return Results.Content(html, "text/html");
}

static async Task<bool> ValidPost(HttpContext context, IAntiforgery antiforgery)
{
    string? session = context.Request.Cookies["synthetic-session"];
    if (!SyntheticSessions.Valid(session))
    {
        return false;
    }
    try
    {
        await antiforgery.ValidateRequestAsync(context);
        return true;
    }
    catch (AntiforgeryValidationException)
    {
        return false;
    }
}

static class SyntheticSessions
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    public static string Issue()
    {
        string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return id + Convert.ToHexString(HMACSHA256.HashData(Key, System.Text.Encoding.ASCII.GetBytes(id)));
    }

    public static bool Valid(string? value)
    {
        if (value is null || value.Length != 128 || !value.All(Uri.IsHexDigit))
            return false;
        byte[] expected = HMACSHA256.HashData(Key, System.Text.Encoding.ASCII.GetBytes(value[..64]));
        return CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(value[64..]));
    }
}
