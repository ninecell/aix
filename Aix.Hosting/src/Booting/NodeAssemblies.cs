using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 管理节点各个入口程序集和内置服务的装载计划。
internal sealed class NodeAssemblies
{
    // 读取、切换和停止使用同一把锁，避免请求读到两版数据。
    private static readonly Lock Gate = new();
    // 仅保留当前节点的入口计划，不登记历史版本。
    private static NodeAssemblies? _current;

    // 取得当前进程版本对应的节点装载计划。
    internal static NodeAssemblies Current
    {
        get
        {
            lock (Gate)
            {
                if (_current is null || _current._assemblies != Assemblies.Current)
                    throw new UsageException("Node is not ready");
                return _current;
            }
        }
    }

    // 当前节点使用的 Aix.Hosting 程序集实例。
    private static readonly Assembly Hosting = typeof(NodeAssemblies).Assembly;
    // 内置服务所在的程序集简单名。
    internal static readonly string HostingName = Hosting.GetName().Name ?? throw new Exception("Missing Hosting assembly name");
    // 按程序集名查找各入口的装载计划。
    private readonly Dictionary<string, AssemblyPlan> _entries;
    // 内置服务共用的装载计划。
    private readonly AssemblyPlan _builtin;

    // 生成本版装载计划所用的完整程序集集合。
    private readonly Assemblies _assemblies;

    // 将初始节点计划关联到当前进程版本。
    internal void Start()
    {
        lock (Gate)
        {
            if (_current is not null) throw new InvalidOperationException("Node already started");
            if (_assemblies != Assemblies.Current) throw new InvalidOperationException("Node assemblies are out of date");
            _current = this;
        }
    }

    // 用待发布的程序集建立节点计划，发布成功后供新请求使用。
    internal static bool TryPublish(ProcessAssemblies.Pending pending, IEnumerable<string> entries)
    {
        var next = new NodeAssemblies(pending.Files, entries);
        lock (Gate)
        {
            if (_current is null || _current._assemblies != Assemblies.Current || !pending.TryPublish())
                return false;
            _current = next;
            return true;
        }
    }

    // 节点停止后拒绝新请求和未提交的候选版本。
    internal static void Stop()
    {
        lock (Gate) _current = null;
    }

    // 只有编排入口和选中服务所在的程序集可以作为节点入口，普通下行依赖不自动取得执行权限。
    internal NodeAssemblies(Assemblies assemblies, IEnumerable<string> entries)
    {
        _assemblies = assemblies;
        _builtin = AssemblyPlan.FromFiles([], AssemblySource.FromLoaded(Hosting));
        var names = entries.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !string.Equals(name, HostingName, StringComparison.OrdinalIgnoreCase));
        _entries = names.ToDictionary(name => name, name => Plan(assemblies, name), StringComparer.OrdinalIgnoreCase);
    }

    // 为指定入口选择私有依赖，并复用当前宿主提供的契约。
    internal static AssemblyPlan Plan(Assemblies assemblies, string entry)
    {
        return assemblies.Plan(entry, Contracts);
    }

    // 列出不同加载上下文必须共用的程序集。
    // 注意：不要共享仅供内部实现使用的库，否则不同服务会共用这些库的静态状态。
    private static readonly AssemblySource[] Contracts =
    [
        // TODO: 干掉这里这种手写列表的方式
        AssemblySource.FromLoaded(Hosting),
        AssemblySource.FromLoaded(typeof(Command).Assembly),
        AssemblySource.FromLoaded(typeof(Conf.Section).Assembly),
        AssemblySource.FromLoaded(typeof(Core.IService).Assembly),
        AssemblySource.FromLoaded(typeof(Http.HttpRequest).Assembly),
        AssemblySource.FromLoaded(typeof(Service.Service).Assembly),
        // 要让业务日志沿用节点的输出位置和级别，日志工厂和接口都必须共享。
        AssemblySource.FromLoaded(typeof(Logging.LoggerFactory).Assembly),
        AssemblySource.FromLoaded(typeof(Microsoft.Extensions.Logging.ILogger).Assembly)
    ];

    // 每次调用取一次当前节点计划。内置命令复用宿主，其他命令必须是本节点允许的入口。
    internal static Assembly LoadCommand(CommandInfo command, out AssemblyContext? context)
    {
        var node = Current;
        context = null;
        if (string.Equals(command.AsmName, HostingName, StringComparison.OrdinalIgnoreCase))
            return Hosting;

        context = node.Get(command.AsmName).CreateContext(command.Path);
        return context.Require(command.AsmName);
    }

    // 按程序集名查找入口的装载计划。不是当前节点的入口时抛出异常。
    internal AssemblyPlan Get(string name)
    {
        return _entries.TryGetValue(name, out var plan)
            ? plan
            : throw new FileLoadException($"Assembly not selected for node: {name}");
    }

    // 按服务所在的程序集名返回对应的装载计划。
    internal AssemblyPlan ForService(string name)
    {
        return string.Equals(name, HostingName, StringComparison.OrdinalIgnoreCase) ? _builtin : Get(name);
    }
}
