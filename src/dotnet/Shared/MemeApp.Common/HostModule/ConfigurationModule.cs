namespace MemeApp.Common.HostModule;

public abstract class ConfigurationModule
{
    public virtual void ConfigureServices(ModuleContext context)
    {
    }

    public virtual Task ExecutePreActionsAsync(
        ModuleContext context,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public virtual Task ExecutePostActionsAsync(
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default) => Task.CompletedTask;
}
