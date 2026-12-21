using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    private List<ServiceEntry> StartOrchestration(NodeOrchestrator plan)
    {
        var type = Assemblies.Require(plan.File).GetType(plan.ClassName, true)!;
        var orchestrator = (IOrchestrator)Activator.CreateInstance(type)!;
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception($"no orchestration found for node {NodeName}");

        foreach (var file in orchestration.ConfigFiles)
            Configure.Load(Basedir, file);

        return StartupOrder.Expand(orchestration.ServiceEntries.Entries, plan.Services);
    }
}
