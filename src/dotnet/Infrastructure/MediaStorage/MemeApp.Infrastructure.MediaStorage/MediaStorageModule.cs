namespace MemeApp.Infrastructure.MediaStorage;

public sealed class MediaStorageModule : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        var settings = context.Configuration
            .GetRequiredSection("MediaStorage")
            .Get<MinioSettings>()!;

        context.Services.AddSingleton(settings);
        context.Services.AddSingleton<IAmazonS3>(
            new AmazonS3Client(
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
