namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 保护进程版本和本次运行的所有权，避免停服和发布同时生效。
    private static readonly Lock Gate = new();
    private static Lifetime? _owner;
    private static Assemblies? _current;

    // 创建候选版本时所属的运行。不能把上一次运行的候选发布到下一次运行。
    private Lifetime? CandidateOwner { get; init; }

    // 当前进程已生效的完整程序集集合。初始化前或运行结束后不可用。
    // 注意：已经创建的装载环境仍按各自的装载计划解析依赖。
    public static Assemblies Current => Volatile.Read(ref _current)
        ?? throw new InvalidOperationException("Process assemblies are not initialized");

    // 设置初始版本。释放返回的对象时，清除本次运行最后生效的集合。
    internal IDisposable Initialize()
    {
        lock (Gate)
        {
            if (_current is not null) throw new InvalidOperationException("Process assemblies already initialized");
            var owner = new Lifetime();
            Volatile.Write(ref _owner, owner);
            Volatile.Write(ref _current, this);
            return owner;
        }
    }

    // 校验候选集合并发布。父版本已过期或本次运行已经结束时返回 false。
    internal bool TryPublish()
    {
        var active = Volatile.Read(ref _current);
        if (active is null || _parentId != active.Id || CandidateOwner != Volatile.Read(ref _owner)) return false;
        foreach (var old in active)
        {
            var name = old.Identity.Name;
            if (Defaults.IsFrameworkName(name) && !ReferenceEquals(Get(name), old))
                throw new FileLoadException($"Cannot replace default assembly: {name}");
        }

        foreach (var name in _nameMapping.Keys)
            if (Defaults.IsFrameworkName(name) && active.Get(name) is null)
                throw new FileLoadException($"Reserved assembly: {name}");

        AssemblyPlan.FromSnapshot(this, _fileMapping.Keys);
        lock (Gate)
        {
            if (active != _current || CandidateOwner != _owner) return false;
            Volatile.Write(ref _current, this);
            return true;
        }
    }

    // 控制本次运行的生命周期，不持有初始集合。
    private sealed class Lifetime : IDisposable
    {
        public void Dispose()
        {
            lock (Gate)
            {
                if (_owner != this) return;
                Volatile.Write(ref _current, null);
                Volatile.Write(ref _owner, null);
            }
        }
    }
}
