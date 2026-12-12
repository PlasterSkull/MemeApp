using Microsoft.Extensions.Hosting;

namespace MemeApp.Infrastructure.MediaStorage;

public static class MediaStorageRegistration
{
    public static void AddMediaStorage(this IHostApplicationBuilder builder)
    {
        const string connectionName = "seaweedfs";
        string bucket = builder.Configuration["MediaStorage:Bucket"] ?? "memes";
        if (!Amazon.S3.Util.AmazonS3Util.ValidateV2Bucket(bucket))
            throw new InvalidOperationException("MediaStorage:Bucket must be a valid S3 bucket name.");
        builder.AddSeaweedFSS3Client(connectionName, settings =>
        {
            var endpoint = settings.Endpoint;
            if (endpoint is null || endpoint.AbsolutePath != "/" || endpoint.UserInfo.Length != 0
                || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0
                || !(endpoint.Scheme == "https" || (endpoint.Scheme == "http" && builder.Environment.IsDevelopment()))
                || (endpoint.Scheme == "https" && endpoint.Port == 80)
                || (endpoint.Scheme == "http" && endpoint.Port == 443))
                throw new InvalidOperationException("Configure a client-reachable S3 origin (HTTPS outside Development).");
            if (string.IsNullOrWhiteSpace(settings.AccessKey) || string.IsNullOrWhiteSpace(settings.SecretKey))
                throw new InvalidOperationException("S3 signing requires both access and secret keys.");
            settings.UseSsl = endpoint.Scheme == "https";
            settings.ForcePathStyle = true;
            settings.DisableHealthChecks = true; // ListBuckets requires unnecessary account-wide permissions.
            settings.ConfigureS3Config = config => config.AuthenticationRegion =
                builder.Configuration["MediaStorage:SigningRegion"] ?? "us-east-1";
        });
        builder.Services.AddSingleton<IMediaStorage>(sp =>
            new S3MediaStorage(sp.GetRequiredKeyedService<IAmazonS3>(connectionName), bucket));
    }
}
