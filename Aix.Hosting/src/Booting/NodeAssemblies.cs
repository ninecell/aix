using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 管理节点各个入口程序集和内置服务的装载计划。
internal sealed class NodeAssemblies
{
    // 协调节点计划的读取、切换和清除，避免发布期间读到与进程程序集集合不匹配的计划。
    private static readonly Lock Gate = new();
    // 当前节点的装载计划，节点尚未启动或已停止时为 null。
    private static NodeAssemblies? _current;

    // 返回与进程当前程序集集合对应的节点装载计划。
    // 注意：节点尚未启动、已停止或计划已过期时抛出异常。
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
    // 按程序集简单名索引的入口装载计划，不含内置服务。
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

    // 尝试同时更新进程的程序集集合和节点装载计划，成功时返回 true。
    // 说明：节点未启动或更新已过期时返回 false；装载计划或程序集校验失败会抛出异常。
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

    // 清除当前节点计划，在节点重新启动前拒绝查询和发布。
    internal static void Stop()
    {
        lock (Gate) _current = null;
    }

    // 为内置服务和指定的入口程序集分别创建装载计划。
    // 注意：仅被其他程序集引用并不会使一个库成为入口，不能直接执行其中的管理命令。
    internal NodeAssemblies(Assemblies assemblies, IEnumerable<string> entries)
    {
        _assemblies = assemblies;
        _builtin = AssemblyPlan.FromFiles([], AssemblySource.FromLoaded(Hosting));
        var names = entries.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !string.Equals(name, HostingName, StringComparison.OrdinalIgnoreCase));
        _entries = names.ToDictionary(name => name, name => Plan(assemblies, name), StringComparer.OrdinalIgnoreCase);
    }

    // 为指定入口生成装载计划，确定哪些依赖要独立加载、哪些与节点共享。
    // 说明：编排、服务和命令必须共用同一份框架接口类型，才能相互传递对象。
    internal static AssemblyPlan Plan(Assemblies assemblies, string entry)
    {
        return assemblies.Plan(entry, Contracts);
    }

    // 各加载上下文引用框架类型时必须共用的程序集。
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

    // 每次执行管理命令前，按节点的当前装载计划加载并返回命令所在的程序集。
    // 说明：Aix.Hosting 中的命令复用已加载的程序集，context 为 null。
    // 注意：其他命令必须来自节点选中的入口，执行结束后须释放返回的 context。
    internal static Assembly LoadCommand(CommandInfo command, out AssemblyContext? context)
    {
        var node = Current;
        context = null;
        if (string.Equals(command.AsmName, HostingName, StringComparison.OrdinalIgnoreCase))
            return Hosting;

        context = node.Get(command.AsmName).CreateContext(command.Path);
        return context.Require(command.AsmName);
    }

    // 按程序集名返回非内置入口的装载计划，未选中该入口时抛出异常。
    internal AssemblyPlan Get(string name)
    {
        return _entries.TryGetValue(name, out var plan)
            ? plan
            : throw new FileLoadException($"Assembly not selected for node: {name}");
    }

    // 登记服务时按程序集名选择装载计划，内置服务共用一份计划。
    internal AssemblyPlan ForService(string name)
    {
        return string.Equals(name, HostingName, StringComparison.OrdinalIgnoreCase) ? _builtin : Get(name);
    }
}
