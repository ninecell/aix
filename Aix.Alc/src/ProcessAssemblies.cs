namespace Aix.Alc;

// 管理进程当前使用的程序集集合，只有宿主能启动、发布和结束本次登记。
internal static class ProcessAssemblies
{
    // 只在切换登记时加锁，读取文件和校验依赖不占用这把锁。
    private static readonly Lock Gate = new();
    private static Registration? _current;

    // 当前生效的程序集集合。未启动或已结束时不可用。
    internal static Assemblies Current => Active.Files;

    private static Registration Active => Volatile.Read(ref _current)
        ?? throw new InvalidOperationException("Process assemblies are not initialized");

    // 设置初始集合，返回结束本次运行的凭证。
    internal static IDisposable Start(Assemblies initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        lock (Gate)
        {
            if (_current is not null) throw new InvalidOperationException("Process assemblies already initialized");
            var owner = new Lifetime();
            Volatile.Write(ref _current, new Registration(owner, initial));
            return owner;
        }
    }

    // 从当前集合准备一次发布，尚不改变进程正在使用的版本。
    internal static Pending Prepare(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        return new Pending(files, removed);
    }

    // 记录本次运行的所有者和当前集合。即使复用同一个集合，每次登记也有独立标记。
    private sealed class Registration(Lifetime owner, Assemblies files)
    {
        internal Lifetime Owner { get; } = owner;
        internal Assemblies Files { get; } = files;
        internal object Stamp { get; } = new();
    }

    // 结束本次运行，不保留已被替换的集合，也不影响后续运行。
    private sealed class Lifetime : IDisposable
    {
        public void Dispose()
        {
            lock (Gate)
            {
                if (_current?.Owner == this) Volatile.Write(ref _current, null);
            }
        }
    }

    // 保存待发布的内容和准备时的登记标记，不持有原集合。
    internal sealed class Pending
    {
        private readonly object _stamp;

        internal Pending(IEnumerable<string> files, IEnumerable<string>? removed)
        {
            // 文件读取期间可能有其他发布，必须在开始读取前确定基准。
            var active = Active;
            _stamp = active.Stamp;
            Files = active.Files.Update(files, removed);
        }

        // 可供宿主预先检查并建立装载计划的新集合。
        internal Assemblies Files { get; }

        // 校验并发布准备好的集合。基准已改变或本次运行已结束时返回 false。
        internal bool TryPublish()
        {
            var active = Volatile.Read(ref _current);
            if (active is null || active.Stamp != _stamp) return false;
            Validate(active.Files);
            lock (Gate)
            {
                if (_current != active) return false;
                Volatile.Write(ref _current, new Registration(active.Owner, Files));
                return true;
            }
        }

        // 拒绝变更默认环境的程序集，并检查新集合的全部依赖。
        private void Validate(Assemblies current)
        {
            foreach (var old in current)
            {
                var name = old.Identity.Name;
                if (Defaults.IsFrameworkName(name) && !ReferenceEquals(Files.Get(name), old))
                    throw new FileLoadException($"Cannot replace default assembly: {name}");
            }

            foreach (var item in Files)
            {
                var name = item.Identity.Name;
                if (Defaults.IsFrameworkName(name) && current.Get(name) is null)
                    throw new FileLoadException($"Reserved assembly: {name}");
            }

            AssemblyPlan.FromSnapshot(Files, Files.Select(item => item.Dll));
        }
    }
}
