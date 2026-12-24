using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 清单决定可选入口，宿主的工程引用声明决定跨环境共用哪些契约。两者不能互相推断。
internal sealed class NodeAssemblies
{
    private static readonly Assembly Hosting = typeof(NodeAssemblies).Assembly;
    private readonly Dictionary<string, AssemblyPlan> _entries;
    private readonly AssemblyPlan _builtin;

    internal CommandCatalog Commands { get; }

    internal NodeAssemblies(AssemblyRegistry registry, CommandCatalog commands, IReadOnlySet<string> files)
    {
        Commands = commands;
        if (Commands.Version != registry.Id) throw new InvalidOperationException("Command catalog is out of date");

        // 内置服务和编排器都要借用当前这份 Hosting，不能各自再装一份。
        ContextRegistry.MakeShared(Hosting);
        _builtin = AssemblyPlan.FromFiles([], Hosting);
        var plan = AssemblyPlan.FromSnapshot(registry, files, Contracts());
        _entries = registry.Entries.Values.Where(m => files.Contains(m.Dll) && plan.IsPrivate(m.Identity.Name))
            .ToDictionary(m => m.Identity.Name, m => plan.ForEntry(m.Identity.Name), StringComparer.OrdinalIgnoreCase);
    }

    private static Assembly[] Contracts()
    {
        var context = AssemblyLoadContext.GetLoadContext(Hosting)!;
        var contracts = Hosting.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Key == "Aix.SharedContract")
            .Select(a => context.LoadFromAssemblyName(new AssemblyName(a.Value!))).ToArray();
        if (contracts.Length == 0) throw new FileLoadException("Missing node contract declarations");
        // 编排器接口和管理命令的父类型定义在当前宿主，必须绑定到本代而非全局按名查找。
        return [Hosting, .. contracts];
    }

    internal AssemblyPlan Get(string name) => _entries.TryGetValue(name, out var plan)
        ? plan : throw new FileLoadException($"Assembly not selected for node: {name}");

    internal AssemblyPlan ForService(string name) =>
        string.Equals(name, Hosting.GetName().Name, StringComparison.OrdinalIgnoreCase) ? _builtin : Get(name);
}
