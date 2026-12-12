using ActualLab.Fusion;
using Amazon.S3;
using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.MediaStorage;
using MemeApp.Infrastructure.MediaStorage.Contracts;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// No host is started; .invalid endpoints and synthetic credentials only.
foreach (string origin in new[] { "https://objects.invalid:9443", "http://objects.invalid:8333" })
{
    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
    {
        EnvironmentName = origin.StartsWith("https:") ? Environments.Production : Environments.Development
    });
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:seaweedfs"] = $"Endpoint={origin};AccessKey=fixture;SecretKey=fixture-only",
        ["MediaStorageSettings:Bucket"] = "checks",
        ["MediaStorageSettings:SigningRegion"] = "eu-west-1"
    });
    ConfigureModules(builder);
    using var services = builder.Services.BuildServiceProvider();
    Require(ReferenceEquals(services.GetRequiredKeyedService<IAmazonS3>("seaweedfs"), services.GetRequiredService<IAmazonS3>()), "duplicate client");
    var storage = services.GetRequiredService<IMediaStorage>();
    var key = new StorageKey("folder/test image.png");
    var download = storage.GetDownloadUrl(key, TimeSpan.FromMinutes(3));
    var upload = await storage.GetUploadUrlAsync(key, "image/png", CancellationToken.None);
    foreach (var (url, seconds) in new[] { (download, 180), (upload, 900) })
    {
        Require(url.GetLeftPart(UriPartial.Authority) == origin, "origin changed");
        Require(url.AbsolutePath == "/checks/folder/test%20image.png", "incorrect object path");
        var query = QueryHelpers.ParseQuery(url.Query);
        Require(int.TryParse(query["X-Amz-Expires"], out int expiry) && Math.Abs(expiry - seconds) <= 1, "incorrect expiry");
        Require(query.ContainsKey("X-Amz-Signature"), "missing signature");
        Require(query["X-Amz-Credential"].ToString().Contains("/eu-west-1/s3/"), "signing region not bound");
        Require(query["X-Amz-SignedHeaders"].ToString().Split(';').Contains("content-type") == (url == upload), "content type signing");
    }
}

foreach (string connection in new[]
{
    "Endpoint=http://objects.invalid;AccessKey=fixture;SecretKey=fixture-only",
    "Endpoint=https://objects.invalid/path;AccessKey=fixture;SecretKey=fixture-only",
    "Endpoint=https://objects.invalid;AccessKey=fixture"
})
{
    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
    builder.Configuration["ConnectionStrings:seaweedfs"] = connection;
    try
    {
        ConfigureModules(builder);
    }
    catch (InvalidOperationException)
    {
        continue;
    }
    throw new InvalidOperationException("unsafe production configuration accepted");
}

static void ConfigureModules(IHostApplicationBuilder builder) =>
    ModulesKeeper.Create<MediaStorageModule>(
        builder, builder.Services, builder.Configuration, builder.Environment, builder.Services.AddFusion())
        .ApplyServicesConfiguration();

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
