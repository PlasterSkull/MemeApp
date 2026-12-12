using MemeApp.Common.HostModule;
using Microsoft.Extensions.Hosting;

namespace MemeApp.Infrastructure.MediaStorage;

public sealed class MediaStorageModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        const string connectionName = "seaweedfs";
        var section = context.Configuration.GetSection(nameof(MediaStorageSettings));
        context.Services.Configure<MediaStorageSettings>(section);
        context.Services.AddOptions<MediaStorageSettings>()
            .Validate(options => Amazon.S3.Util.AmazonS3Util.ValidateV2Bucket(options.Bucket), "Invalid S3 bucket name.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.SigningRegion), "A signing region is required.")
            .ValidateOnStart();

        context.HostBuilder.AddSeaweedFSS3Client(connectionName, settings =>
        {
            var endpoint = settings.Endpoint;
            if (endpoint is null || endpoint.AbsolutePath != "/" || endpoint.UserInfo.Length != 0
                || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0
                || !(endpoint.Scheme == "https" || (endpoint.Scheme == "http" && context.HostEnvironment.IsDevelopment()))
                || (endpoint.Scheme == "https" && endpoint.Port == 80)
                || (endpoint.Scheme == "http" && endpoint.Port == 443))
                throw new InvalidOperationException("Configure a client-reachable S3 origin (HTTPS outside Development).");
            if (string.IsNullOrWhiteSpace(settings.AccessKey) || string.IsNullOrWhiteSpace(settings.SecretKey))
                throw new InvalidOperationException("S3 signing requires both access and secret keys.");
            settings.UseSsl = endpoint.Scheme == "https";
            settings.ForcePathStyle = true;
            settings.DisableHealthChecks = true; // ListBuckets requires unnecessary account-wide permissions.
            // The Toolkit callback has no service provider. Bind the same section instead of building a second provider.
            var clientOptions = section.Get<MediaStorageSettings>() ?? new MediaStorageSettings();
            settings.ConfigureS3Config = config => config.AuthenticationRegion = clientOptions.SigningRegion;
        });
        context.Services.AddSingleton<IMediaStorage, S3MediaStorage>();
    }
}
