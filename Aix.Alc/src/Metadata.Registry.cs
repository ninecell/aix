namespace Aix.Alc;

public sealed partial record Metadata
{
    // 名册的锁: 下面两张表都是普通字典, 读写一律在这把锁里; 扫描只做一次的标记 _scanned(见 Metadata.Scanner.cs)也由它保护
    private static readonly Lock Gate = new();

    // 按程序集名查，不区分大小写，与运行时按名解析同一个口径。
    // 比较器就地写, 别提成静态字段放到别的分部文件里: 分部类跨文件的静态字段谁先初始化没有保证,
    // 这里先跑的话那个字段还是 null, 字典会悄悄退回区分大小写
    private static readonly Dictionary<string, Metadata> MetaCache = new(StringComparer.OrdinalIgnoreCase);

    // 文件路径 -> 程序集名(meta.Name.Name)
    private static readonly Dictionary<string, string> File2NameCache = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    // 登记一份, 返回名册里登记的那份。一个程序集名只对应一个文件:
    // 同一个文件再登记一次(路径、内容都没变)返回在册那份; 换了路径(内容相同也算)或同一路径内容变了都报错
    private static Metadata AddMeta(Metadata meta)
    {
        lock (Gate)
        {
            if (MetaCache.TryGetValue(meta.Name.Name!, out var old))
                return SamePath(meta.Dll, old.Dll) && meta == old ? old : throw Conflict(meta, old);
            MetaCache.Add(meta.Name.Name!, meta);
            File2NameCache.TryAdd(meta.Dll, meta.Name.Name!);
            return meta;
        }
    }

    // 根据 assembly name 获取对应的 metadata 数据
    // name: assembly.Name
    public static Metadata? Get(string name)
    {
        lock (Gate)
        {
            return MetaCache.GetValueOrDefault(name);
        }
    }

    // 按文件查名册: 只认进了名册的那个文件
    internal static Metadata? GetByFile(string file)
    {
        lock (Gate)
        {
            var name = File2NameCache.GetValueOrDefault(file);
            return name == null ? null : MetaCache.GetValueOrDefault(name);
        }
    }

    // 名册快照: 调用这一刻的全部条目(之后的登记不会反映进来)
    public static IReadOnlyDictionary<string, Metadata> Metas()
    {
        lock (Gate)
        {
            return new Dictionary<string, Metadata>(MetaCache, StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static IReadOnlyList<string> Files()
    {
        lock (Gate)
        {
            return [.. MetaCache.Values.Select(m => m.Dll)];
        }
    }

    // 测试之间清空文件名册，不影响已经创建的装载环境。
    internal static void Clear()
    {
        lock (Gate)
        {
            MetaCache.Clear();
            File2NameCache.Clear();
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
