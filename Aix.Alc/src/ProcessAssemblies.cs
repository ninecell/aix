namespace Aix.Alc;

// 管理进程当前使用的程序集集合，负责初始化、更新和清理。
internal static class ProcessAssemblies
{
    // 保护当前集合的登记、替换和清除，防止并发发布覆盖彼此的结果。
    private static readonly Lock Gate = new();

    // 当前的登记记录，包含生效的集合、登记凭证和发布标记。未登记时为 null。
    private static Registration? State
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    // 获取进程当前使用的程序集集合。尚未登记或登记已结束时抛出异常。
    internal static Assemblies Current => Active.Files;

    // 取得有效的登记记录，未登记时拒绝读取或准备更新。
    private static Registration Active =>
        State ?? throw new Exception("Process assemblies are not initialized");

    // 登记初始程序集集合，返回用于结束本次登记的凭证。
    // 注意：释放凭证前不能重复登记，即使中途更新了集合也一样。
    internal static IDisposable Start(Assemblies initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        lock (Gate)
        {
            if (State is not null) throw new Exception("Process assemblies already initialized");
            var owner = new Lifetime();
            State = new Registration(owner, initial);
            return owner;
        }
    }

    // 根据新增、替换的文件和要移除的程序集名生成待发布的集合。
    // 说明：只有 TryPublish 成功后，Current 才会返回新集合。
    internal static Pending Prepare(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        return new Pending(files, removed);
    }

    // 记录本次运行使用的程序集集合及其发布标记。
    private sealed class Registration(Lifetime owner, Assemblies files)
    {
        // 本次运行的登记凭证。发布新集合时沿用同一份凭证。
        internal Lifetime Owner { get; } = owner;
        internal Assemblies Files { get; } = files;
        // 区分每次登记和发布，防止旧的更新覆盖后来重新登记的同一份集合。
        internal object Stamp { get; } = new();
    }

    // Start 返回的登记凭证，用于控制本次运行中程序集集合的有效期。
    // 说明：释放凭证会清除本次运行最后生效的集合，不影响之后的登记。
    private sealed class Lifetime : IDisposable
    {
        public void Dispose()
        {
            lock (Gate)
            {
                if (State?.Owner == this) State = null;
            }
        }
    }

    // 待发布的程序集更新，供调用方先检查新集合，再决定是否发布。
    // 说明：用准备时的发布标记判断更新是否过期，无需保留整个旧集合。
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

        // 准备发布的新程序集集合，可在发布前用它检查依赖和创建装载计划。
        internal Assemblies Files { get; }

        // 校验并发布新集合，成功时返回 true。
        // 说明：准备期间若已有其他发布或本次登记已结束，返回 false；依赖或程序集冲突会抛出异常。
        internal bool TryPublish()
        {
            var active = State;
            if (active is null || active.Stamp != _stamp) return false;
            Validate(active.Files);
            lock (Gate)
            {
                if (State != active) return false;
                State = new Registration(active.Owner, Files);
                return true;
            }
        }

        // 检查新集合的依赖是否齐全，并拒绝增删或替换 .NET 启动器已指定的程序集。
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
