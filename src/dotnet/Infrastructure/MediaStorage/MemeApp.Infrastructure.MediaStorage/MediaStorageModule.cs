namespace MemeApp.Infrastructure.MediaStorage;

public sealed class MediaStorageModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        var settings = context.Configuration
            .GetRequiredSection("MediaStorage")
            .Get<MinioSettings>()
            ?? throw new InvalidOperationException("MediaStorage configuration section is missing or empty.");

        context.Services.AddSingleton(settings);
        context.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(
            settings.AccessKey,
            settings.SecretKey,
            new AmazonS3Config
            {
                ServiceURL = settings.Endpoint,
                ForcePathStyle = true,
            }));
        context.Services.AddSingleton<IMediaStorage, MinioMediaStorage>();
    }
}
