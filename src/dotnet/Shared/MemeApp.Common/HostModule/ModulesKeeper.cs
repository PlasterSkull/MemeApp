using ActualLab.Fusion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Collections.Immutable;

namespace MemeApp.Common.HostModule;

public sealed class ModulesKeeper
{
    private readonly ImmutableList<ConfigurationModule> _modules;
    private readonly ModuleContext _context;

    private ModulesKeeper(ImmutableList<ConfigurationModule> modules, ModuleContext context)
    {
        _modules = modules;
        _context = context;
    }

    public static ModulesKeeper Create<TRootModule>(
        IHostApplicationBuilder hostBuilder,
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment hostEnvironment,
        FusionBuilder fusionBuilder)
        where TRootModule : ConfigurationModule
    {
        var ordered = TopologicalSort(typeof(TRootModule));
        var context = new ModuleContext
        {
            HostBuilder = hostBuilder,
            Services = services,
            Configuration = configuration,
            HostEnvironment = hostEnvironment,
            ModuleAssemblies = ordered
                .Select(moduleType => moduleType.Assembly)
                .Distinct()
                .ToImmutableList(),
            FusionBuilder = fusionBuilder,
        };
        var modules = ordered
            .Select(moduleType => (ConfigurationModule)Activator.CreateInstance(moduleType)!)
            .ToImmutableList();

        return new ModulesKeeper(modules, context);
    }

    public void ApplyServicesConfiguration() =>
        _modules.ForEach(module => module.ConfigureServices(_context));

    public async Task ExecutePreActionsAsync(CancellationToken cancellationToken = default)
    {
        foreach (var module in _modules)
        {
            await module
                .ExecutePreActionsAsync(_context, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task ExecutePostActionsAsync(
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        foreach (var module in _modules)
        {
            await module
                .ExecutePostActionsAsync(serviceProvider, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static List<Type> TopologicalSort(Type rootType)
    {
        var visited = new HashSet<Type>();
        var visiting = new HashSet<Type>();
        var result = new List<Type>();

        Visit(rootType);

        return result;

        void Visit(Type type)
        {
            if (visited.Contains(type))
            {
                return;
            }

            if (!visiting.Add(type))
            {
                throw new InvalidOperationException(
                    $"Circular module dependency detected involving '{type.FullName}'.");
            }

            foreach (var dependency in GetDependencies(type))
            {
                Visit(dependency);
            }

            visiting.Remove(type);
            visited.Add(type);
            result.Add(type);
        }
    }

    private static IEnumerable<Type> GetDependencies(Type moduleType) =>
        moduleType
            .GetCustomAttributes(typeof(IDependsOnModule), inherit: true)
            .Cast<IDependsOnModule>()
            .Select(attribute => attribute.ModuleType);
}
