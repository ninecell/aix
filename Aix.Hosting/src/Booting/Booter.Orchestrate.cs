using System.Reflection;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

using Orchestration = Aix.Hosting.Orchestration.Orchestration;

internal partial class Booter
{
    // 执行当前节点的编排方法，加载指定的配置文件并确定服务启动顺序。
    private List<ServiceEntry> StartOrchestration(NodeOrchestrator plan)
    {
        var orchestration = new Orchestration();
        using (var context = plan.Assemblies.Get(plan.AssemblyName).CreateContext($"orchestrator:{NodeName}"))
        {
            var assembly = context.Require(plan.AssemblyName);
            if (assembly.ManifestModule.ResolveMethod(plan.MethodToken) is not MethodInfo method)
                throw new MissingMethodException($"Orchestrator not found in {plan.AssemblyName}");
            var configure = method.CreateDelegate<Action<Orchestration>>();
            configure(orchestration);
        }

        foreach (var file in orchestration.ConfigFiles)
            ConfigSpaces.LoadMain(Basedir, file);

        return StartupOrder.Expand(orchestration.ServiceEntries.Entries, plan.Services);
    }
}
