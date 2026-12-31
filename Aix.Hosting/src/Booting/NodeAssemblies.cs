using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Booting;

// 节点尚未启动、已停止或装载计划与当前程序集集合不匹配时，无法取得有效的节点计划。
internal sealed class NodeNotReadyException() : InvalidOperationException("Node is not ready");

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
                if (_current is null || !_current.Matches(Assemblies.Current))
                    throw new NodeNotReadyException();
                return _current;
            }
        }
    }

    // 当前节点使用的 Aix.Hosting 程序集实例。
    private static readonly Assembly Hosting = typeof(NodeAssemblies).Assembly;

    // 内置服务所在的程序集简单名。
    internal static readonly string HostingName =
        Hosting.GetName().Name ?? throw new Exception("Missing Hosting assembly name");

    // 按程序集简单名索引的入口装载计划，不含内置服务。
    private readonly Dictionary<string, AssemblyPlan> _entries;

    // 内置服务共用的装载计划。
    private readonly AssemblyPlan _builtin;

    // 只用原集合核对版本。计划已保留各入口所需的内容，不应让失效的计划留住整个集合。
    private readonly WeakReference<Assemblies> _source;

    // 检查计划是否按给定的程序集集合生成。
    private bool Matches(Assemblies assemblies) => _source.TryGetTarget(out var source) && source == assemblies;

    // 已经启用过的计划不能再次启动，否则停服前的更新可能在重启后生效。
    private bool _started;

    // 将初始节点计划关联到当前进程版本。
    internal void Start()
    {
        lock (Gate)
        {
            if (_started || _current is not null) throw new InvalidOperationException("Node already started");
            if (!Matches(Assemblies.Current))
                throw new InvalidOperationException("Node assemblies are out of date");
            _started = true;
            _current = this;
        }
    }

    // 根据文件变化和新入口更新进程集合与节点计划，成功时返回 true。
    // 注意：只允许从当前计划发布。准备期间节点停止或版本改变时返回 false。
    internal bool TryPublish(IEnumerable<string> files, IEnumerable<string> entries,
        IEnumerable<string>? removed = null)
    {
        ProcessAssemblies.Publication active;
        lock (Gate)
        {
            if (_current != this) return false;
            active = ProcessAssemblies.Active;
            if (!Matches(active.Assemblies)) return false;
        }

        // 读取文件、检查依赖和生成计划都可能耗时，不能阻塞其他请求查询当前计划。
        var pending = active.Prepare(files, removed);
        if (!pending.TryValidate()) return false;
        var next = new NodeAssemblies(pending.Assemblies, entries);
        lock (Gate)
        {
            if (_current != this || !pending.TryPublish()) return false;
            next._started = true;
            _current = next;
            return true;
        }
    }

    // 清除当前节点计划，在节点重新启动前拒绝查询和发布。
    internal static void Stop()
    {
        lock (Gate)
        {
            _current = null;
        }
    }

    // 为内置服务和指定的入口程序集分别创建装载计划。
    // 注意：仅被其他程序集引用的依赖库不会自动获得独立的入口计划。
    internal NodeAssemblies(Assemblies assemblies, IEnumerable<string> entries)
    {
        _source = new WeakReference<Assemblies>(assemblies);
        _builtin = AssemblyPlan.FromFiles([], AssemblyExport.FromLoaded(Hosting));
        var names = entries.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !string.Equals(name, HostingName, StringComparison.OrdinalIgnoreCase));
        var builder = new AssemblyPlan.Builder(assemblies, Contracts);
        _entries = names.ToDictionary(name => name, builder.Plan, StringComparer.OrdinalIgnoreCase);
    }

    // 为指定入口生成装载计划，确定哪些依赖要独立加载、哪些与节点共享。
    // 说明：编排、服务和命令必须共用同一份框架接口类型，才能相互传递对象。
    internal static AssemblyPlan Plan(Assemblies assemblies, string entry)
    {
        return assemblies.Plan(entry, Contracts);
    }

    // 各加载上下文引用框架类型时必须共用的程序集。
    // 注意：不要共享仅供内部实现使用的库，否则不同服务会共用这些库的静态状态。
    private static readonly AssemblyExport[] Contracts =
    [
        // TODO: 干掉这里这种手写列表的方式
        AssemblyExport.FromLoaded(Hosting),
        AssemblyExport.FromLoaded(typeof(Command).Assembly),
        AssemblyExport.FromLoaded(typeof(Conf.Section).Assembly),
        AssemblyExport.FromLoaded(typeof(Core.IService).Assembly),
        AssemblyExport.FromLoaded(typeof(Http.HttpRequest).Assembly),
        AssemblyExport.FromLoaded(typeof(Service.Service).Assembly),
        // 要让业务日志沿用节点的输出位置和级别，日志工厂和接口都必须共享。
        AssemblyExport.FromLoaded(typeof(Logging.LoggerFactory).Assembly),
        AssemblyExport.FromLoaded(typeof(Microsoft.Extensions.Logging.ILogger).Assembly)
    ];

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
