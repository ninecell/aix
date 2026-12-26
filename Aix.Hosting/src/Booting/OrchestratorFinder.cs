using Aix.Alc;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 查找并检查节点的编排器类型。
internal static class OrchestratorFinder
{
    // 从指定的程序集中找出唯一可实例化的编排器。
    // 注意：编排器必须是封闭类型，并提供公共无参构造函数。
    internal static Type Find(TypeSnapshot types, IReadOnlySet<string> candidates)
    {
        var contract = types.Resolve<IOrchestrator>();
        var matches = types.FindAll(type =>
            candidates.Contains(types.SourceFile(type)) &&
            !type.IsInterface && !type.IsAbstract && contract.IsAssignableFrom(type));

        if (matches.Length == 0)
            throw new Exception("no IOrchestrator in the selected assemblies, implement one in the node project");
        if (matches.Length > 1)
            throw new Exception($"duplicate IOrchestrator: {matches[0].FullName} and {matches[1].FullName}, " +
                                "keep exactly one in the selected assemblies (shared libraries must not have one)");

        var entry = matches[0];
        if (entry.ContainsGenericParameters)
            throw new Exception($"orchestrator must be a closed type: {entry.FullName}");
        if (entry.GetConstructor(Type.EmptyTypes) is null)
            throw new Exception($"orchestrator has no public parameterless constructor: {entry.FullName}");
        return entry;
    }
}
