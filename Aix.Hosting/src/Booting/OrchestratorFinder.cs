using System.Reflection;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 在业务程序集里找编排器(IOrchestrator 实现类)
// 规矩:有且只有一个——共享库里放编排器会跟节点工程自己的撞上,启动当场报,报错点名两边类型
internal static class OrchestratorFinder
{
    // 从一组类型里挑出唯一的编排器并造出实例
    internal static IOrchestrator Find(IEnumerable<Type> types)
    {
        var found = new List<Type>();
        var scanned = 0;
        foreach (var type in types)
        {
            scanned++;
            if (type.IsInterface || type.IsAbstract) continue;
            if (typeof(IOrchestrator).IsAssignableFrom(type)) found.Add(type);
        }

        switch (found.Count)
        {
            case 0:
                throw new Exception(
                    $"no IOrchestrator in the loaded assemblies, implement one in the node project ({scanned} types scanned)");
            case > 1:
                throw new Exception(
                    $"duplicate IOrchestrator: {found[0].FullName} and {found[1].FullName}, " +
                    "keep exactly one in the loaded assemblies (shared libraries must not have one)");
        }

        var orchestratorType = found[0];
        // 开放泛型造不出实例,拦在这里,别让 Activator 抛一堆反射细节
        if (orchestratorType.ContainsGenericParameters)
            throw new Exception($"orchestrator must be a closed type: {orchestratorType.FullName}");
        if (orchestratorType.GetConstructor(Type.EmptyTypes) is null)
            throw new Exception($"orchestrator has no public parameterless constructor: {orchestratorType.FullName}");

        // 造出来调一次就用完即弃:实例和 Type 都不收藏,
        // 框架长期持有的只有 Orchestrate() 交出来的纯数据,免得钉住业务程序集
        return (IOrchestrator)Activator.CreateInstance(orchestratorType)!;
    }

    // 取程序集的全部类型。GetTypes 会强制解析程序集里每个类型,
    // 清单漏配了依赖就在这里炸(比启动到一半才炸好),包一层给人看得懂的错
    internal static Type[] Types(Assembly asm)
    {
        try
        {
            return asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            throw new Exception($"failed to load types in '{asm.FullName}', missing dependencies?", e);
        }
    }
}
