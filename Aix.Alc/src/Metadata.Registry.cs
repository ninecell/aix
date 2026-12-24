namespace Aix.Alc;

public sealed partial record Metadata
{
    // 只串行化整份名册的发布。读者取得快照后不再经过这里。
    private static readonly Lock Gate = new();
    private static AssemblyRegistry _current = AssemblyRegistry.FromFiles([]);
    internal static AssemblyRegistry Current => Volatile.Read(ref _current);

    private static Metadata AddMeta(Metadata meta) => Register([meta])[0];

    private static IReadOnlyList<Metadata> Register(List<Metadata> metas)
    {
        lock (Gate)
        {
            var entries = new Dictionary<string, Metadata>(_current.Entries, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < metas.Count; i++)
            {
                var meta = metas[i];
                var name = meta.Identity.Name;
                var old = entries.GetValueOrDefault(name) ?? _current.GetByFile(meta.Dll);
                if (old is null) entries.Add(name, meta);
                else if (SamePath(meta.Dll, old.Dll) && meta.SameContent(old)) metas[i] = old;
                else throw Conflict(meta, old);
            }
            if (entries.Count != _current.Entries.Count)
                Volatile.Write(ref _current, _current.Next(entries.Values));
            return metas;
        }
    }

    internal static bool TryPublish(AssemblyRegistry candidate)
    {
        var current = Current;
        if (!candidate.Follows(current)) return false;
        candidate.Validate(current);
        lock (Gate)
        {
            if (!candidate.Follows(_current)) return false;
            Volatile.Write(ref _current, candidate);
            return true;
        }
    }

    public static Metadata? Get(string name) => Current.Get(name);
    public static IReadOnlyDictionary<string, Metadata> Metas() => Current.Entries;
    internal static IReadOnlyList<string> Files() => [.. Current.Entries.Values.Select(m => m.Dll)];

    // 清空文件名册，不影响已经创建的装载环境。
    internal static void Clear()
    {
        lock (Gate)
        {
            Volatile.Write(ref _current, AssemblyRegistry.FromFiles([]));
            _scanned = false;
        }
    }

    // 撞名报错, 带两份的文件路径: 同一路径是登记之后文件被换了, 不同路径是同一个程序集部署了不止一份
    private static Exception Conflict(Metadata meta, Metadata old)
    {
        return SamePath(meta.Dll, old.Dll)
            ? new Exception($"assembly file changed since scan: '{meta.Dll}', registered {old.Guid}, now {meta.Guid}")
            : new Exception(Duplicated(meta.Name.Name!, [old.Dll, meta.Dll]));
    }

    // 同一个程序集出现在多个文件里: 一个程序集只能部署一份, 报错列出全部路径
    private static string Duplicated(string name, IEnumerable<string> files)
    {
        return $"assembly '{name}' is deployed more than once: {string.Join(", ", files.Select(f => $"'{f}'"))}";
    }

    // 路径比较口径跟文件系统走: Windows 不分大小写, 其余平台区分
    private static bool SamePath(string a, string b)
    {
        return string.Equals(a, b,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
