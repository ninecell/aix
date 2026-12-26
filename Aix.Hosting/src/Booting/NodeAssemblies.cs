using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 节点清单决定可选入口。跨环境的框架类型必须来自当前宿主使用的程序集实例。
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

    // 只借用跨环境使用的契约，不能因宿主也引用某个实现库就共享它的静态状态。
    private static Assembly[] Contracts()
    {
        return
        [
            // TODO: 干掉这里这种手写列表的方式
            Hosting,
            typeof(Command).Assembly,
            typeof(Conf.Section).Assembly,
            typeof(Core.IService).Assembly,
            typeof(Http.HttpRequest).Assembly,
            typeof(Service.Service).Assembly,
            // 业务日志使用节点配置的输出和级别，工厂与返回的接口必须一起复用。
            typeof(Logging.LoggerFactory).Assembly,
            typeof(Microsoft.Extensions.Logging.ILogger).Assembly
        ];
    }

    internal AssemblyPlan Get(string name)
    {
        return _entries.TryGetValue(name, out var plan)
            ? plan
            : throw new FileLoadException($"Assembly not selected for node: {name}");
    }

    internal AssemblyPlan ForService(string name)
    {
        return string.Equals(name, Hosting.GetName().Name, StringComparison.OrdinalIgnoreCase) ? _builtin : Get(name);
    }
}
