using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 管理节点各个入口程序集和内置服务的装载计划。
internal sealed class NodeAssemblies
{
    // 当前节点使用的 Aix.Hosting 程序集实例。
    private static readonly Assembly Hosting = typeof(NodeAssemblies).Assembly;
    // 按程序集名查找各入口的装载计划。
    private readonly Dictionary<string, AssemblyPlan> _entries;
    // 内置服务共用的装载计划。
    private readonly AssemblyPlan _builtin;

    // 与节点程序集来自同一次扫描的命令清单。
    internal CommandCatalog Commands { get; }

    // 为清单中的每个入口生成装载计划，并核对命令表是否来自同一次扫描。
    internal NodeAssemblies(Assemblies assemblies, CommandCatalog commands, IReadOnlySet<string> files)
    {
        Commands = commands;
        if (Commands.Version != assemblies.Id) throw new InvalidOperationException("Command catalog is out of date");

        // 内置服务和编排器必须使用同一个 Aix.Hosting 实例，否则相同的接口会被视为不同类型。
        ContextRegistry.MakeShared(Hosting);
        _builtin = AssemblyPlan.FromFiles([], Hosting);
        var plan = AssemblyPlan.FromSnapshot(assemblies, files, Contracts);
        _entries = assemblies.Where(m => files.Contains(m.Dll) && plan.IsPrivate(m.Identity.Name))
            .ToDictionary(m => m.Identity.Name, m => plan.ForEntry(m.Identity.Name), StringComparer.OrdinalIgnoreCase);
    }

    // 列出不同加载上下文必须共用的程序集。
    // 注意：不要共享仅供内部实现使用的库，否则不同服务会共用这些库的静态状态。
    private static readonly Assembly[] Contracts =
    [
        // TODO: 干掉这里这种手写列表的方式
        Hosting,
        typeof(Command).Assembly,
        typeof(Conf.Section).Assembly,
        typeof(Core.IService).Assembly,
        typeof(Http.HttpRequest).Assembly,
        typeof(Service.Service).Assembly,
        // 要让业务日志沿用节点的输出位置和级别，日志工厂和接口都必须共享。
        typeof(Logging.LoggerFactory).Assembly,
        typeof(Microsoft.Extensions.Logging.ILogger).Assembly
    ];

    // 按程序集名查找入口的装载计划。入口不在节点清单中时抛出异常。
    internal AssemblyPlan Get(string name)
    {
        return _entries.TryGetValue(name, out var plan)
            ? plan
            : throw new FileLoadException($"Assembly not selected for node: {name}");
    }

    // 按服务所在的程序集名返回对应的装载计划。
    internal AssemblyPlan ForService(string name)
    {
        return string.Equals(name, Hosting.GetName().Name, StringComparison.OrdinalIgnoreCase) ? _builtin : Get(name);
    }
}
