using Aix.Alc;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

internal static class OrchestratorFinder
{
    // 内置程序集只贡献服务，编排器必须出自节点清单。
    internal static Type Find(TypeSnapshot types, IReadOnlySet<string> candidates)
    {
        var contract = types.Resolve<IOrchestrator>();
        var matches = types.FindAll(type =>
            candidates.Contains(type.Assembly.Location) &&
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
