using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    // 运行编排器，加载指定的配置文件并确定服务启动顺序。
    private List<ServiceEntry> StartOrchestration(NodeOrchestrator plan)
    {
        using var context = plan.Assemblies.Get(plan.AssemblyName).CreateContext($"orchestrator:{NodeName}");
        var assembly = context.Require(plan.AssemblyName);
        // 找不到编排器类型时会抛出异常，扫描时也已确认该类型有公共无参构造函数。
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
