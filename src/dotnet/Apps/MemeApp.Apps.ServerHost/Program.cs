using System.Net;
using System.Security.Cryptography;
using MemeApp.Apps.ServerHost;
using MemeApp.Apps.UI.Core.App;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
bool synthetic = builder.Configuration["SyntheticRegistration:Enabled"] == "true";
const string syntheticOrigin = "http://127.0.0.1:5188";
if (synthetic)
{
    if (!builder.Environment.IsDevelopment()
        || builder.Configuration.GetSection("Kestrel:Endpoints").Exists()
        || !string.IsNullOrEmpty(builder.Configuration["urls"]))
    {
        throw new InvalidOperationException("Synthetic registration requires Development, no configured endpoints or URLs, and the fixed loopback listener.");
    }

    builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 5188));
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddAntiforgery(options =>
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.None; // Fixed loopback HTTP; never deployed.
    });
    builder.Services.AddSingleton<SyntheticRegistrationStore>();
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
            || context.Request.Host.Value != "127.0.0.1:5188"
            || (HttpMethods.IsPost(context.Request.Method) && context.Request.Headers.Origin != syntheticOrigin))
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
        return RenderSynthetic(context, antiforgery, store, store.Request(session, form["email"].ToString()));
    }).DisableAntiforgery();

    app.MapPost("/_synthetic/complete", async (HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store) =>
    {
        if (!await ValidPost(context, antiforgery))
        {
            return Results.StatusCode(403);
        }
        var form = await context.Request.ReadFormAsync();
        string session = context.Request.Cookies["synthetic-session"]!;
        return RenderSynthetic(context, antiforgery, store, store.Complete(session, form["email"].ToString(),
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

static IResult RenderSynthetic(HttpContext context, IAntiforgery antiforgery, SyntheticRegistrationStore store, string message)
{
    string? session = context.Request.Cookies["synthetic-session"];
    if (session is null || session.Length != 64 || !session.All(Uri.IsHexDigit))
    {
        session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        context.Response.Cookies.Append("synthetic-session", session, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = false, // Only fixed loopback HTTP; session exists for the life of this browser.
            IsEssential = true,
            Path = "/_synthetic"
        });
    }
    string token = antiforgery.GetAndStoreTokens(context).RequestToken!;
    return Results.Content(SyntheticRegistrationPage.Render(token, message, store.Mailbox(session)), "text/html");
}

static async Task<bool> ValidPost(HttpContext context, IAntiforgery antiforgery)
{
    string? session = context.Request.Cookies["synthetic-session"];
    if (session is null || session.Length != 64 || !session.All(Uri.IsHexDigit))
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
