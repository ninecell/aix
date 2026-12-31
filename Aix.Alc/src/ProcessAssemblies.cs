namespace Aix.Alc;

// 登记进程的初始程序集集合，并发布后续版本。
internal static class ProcessAssemblies
{
    // 串行执行首次登记和版本切换，防止并发发布覆盖彼此的结果。
    private static readonly Lock Gate = new();

    // 获取进程当前使用的程序集集合。尚未登记时抛出异常。
    internal static Assemblies Current => Active.Assemblies;

    // 当前生效的版本。仅在首次登记前为 null。
    private static Publication? State
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    // 取得当前生效的版本，未登记时拒绝读取或准备更新。
    internal static Publication Active =>
        State ?? throw new Exception("Process assemblies are not initialized");

    // 登记进程的初始程序集集合。
    // 注意：每个进程只能成功登记一次，之后只能通过发布更新来切换版本。
    internal static void Register(Assemblies initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        lock (Gate)
        {
            if (State is not null) throw new Exception("Process assemblies already initialized");
            State = new Publication(initial);
        }
    }

    // 将生效的程序集集合和发布标记作为一个整体切换，保证读取时二者一致。
    internal sealed class Publication(Assemblies assemblies)
    {
        internal Assemblies Assemblies { get; } = assemblies;

        // 标识本次发布。即使文件内容完全相同，每次发布也使用不同的标记。
        internal object Stamp { get; } = new();

        // 以本版本为基准，根据新增、替换的文件和要移除的程序集名生成待发布的集合。
        // 说明：只有 TryPublish 成功后，Current 才会返回新集合。
        internal Pending Prepare(IEnumerable<string> files, IEnumerable<string>? removed = null)
        {
            return new Pending(this, files, removed);
        }
    }

    // 待发布的程序集更新，供调用方先检查新集合，再决定是否发布。
    // 说明：用准备时的发布标记判断更新是否过期，无需保留整个旧集合。
    internal sealed class Pending
    {
        // 记录准备更新时的发布标记，供 TryPublish 判断本次更新是否已过期。
        // 说明：Prepare 在读取文件前保存基准版本的 Stamp，之后 _stamp 不再改变。
        // 首次登记生成初始标记，每次发布成功都会换用新标记，使基于旧标记的更新失效。
        private readonly object _stamp;

        // 候选集合及其基准不会改变，可在进入发布锁前完成校验。
        private volatile bool _validated;

        internal Pending(Publication active, IEnumerable<string> files, IEnumerable<string>? removed)
        {
            _stamp = active.Stamp;
            // update 会创建新的 assemblies 实例，不会修改已有实例
            Assemblies = active.Assemblies.Update(files, removed);
            Changes = new AssemblyChanges(active.Assemblies, Assemblies);
        }

        // 准备发布的新程序集集合，可在发布前用它检查依赖和创建装载计划。
        internal Assemblies Assemblies { get; }

        // 根据准备时的基准计算的文件差异和上行依赖范围。
        internal AssemblyChanges Changes { get; }

        // 校验待发布的集合。基准已过期时返回 false，依赖缺失或程序集冲突时抛出异常。
        internal bool TryValidate()
        {
            var active = Active;
            // 严格控制
            if (active.Stamp != _stamp) return false;
            if (_validated) return true;
            Validate(active.Assemblies);
            _validated = true;
            return true;
        }

        // 校验并发布新集合。准备或校验期间已有其他版本发布时返回 false。
        internal bool TryPublish()
        {
            if (!TryValidate()) return false;
            lock (Gate)
            {
                if (Active.Stamp != _stamp) return false;
                State = new Publication(Assemblies);
                return true;
            }
        }

        // 检查新集合的依赖是否齐全，并拒绝增删或替换 .NET 启动器已指定的程序集。
        private void Validate(Assemblies current)
        {
            foreach (var old in current)
            {
                var name = old.Identity.Name;
                if (Defaults.IsFrameworkName(name) && !ReferenceEquals(Assemblies.Get(name), old))
                    throw new FileLoadException($"Cannot replace default assembly: {name}");
            }

            foreach (var item in Assemblies)
            {
                var name = item.Identity.Name;
                if (Defaults.IsFrameworkName(name) && current.Get(name) is null)
                    throw new FileLoadException($"Reserved assembly: {name}");
            }

            AssemblyPlan.FromSnapshot(Assemblies, Assemblies.Select(item => item.Dll));
        }
    }
}
