using Aix.Alc;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    private List<ServiceEntry> StartOrchestration(NodeOrchestrator plan)
    {
        using var context = ContextRegistry.CreateTemporary($"orchestrator:{NodeName}", plan.Assemblies.Get(plan.AssemblyName));
        var assembly = context.LoadFromAssemblyName(new System.Reflection.AssemblyName(plan.AssemblyName));
        var type = assembly.GetType(plan.ClassName, true)!;
        var orchestrator = (IOrchestrator)Activator.CreateInstance(type)!;
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception($"no orchestration found for node {NodeName}");

        foreach (var file in orchestration.ConfigFiles)
            ConfigSpaces.LoadMain(Basedir, file);

        return StartupOrder.Expand(orchestration.ServiceEntries.Entries, plan.Services);
    }
}
