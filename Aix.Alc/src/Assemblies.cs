using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

// 保存一组程序集的元数据和文件内容，供类型扫描和代码装载使用。
public sealed partial class Assemblies : IReadOnlyCollection<Metadata>
{
    // 按程序集名查找时忽略大小写。
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    // 文件路径在 Windows 上忽略大小写，在其他系统上区分大小写。
    private static readonly StringComparer PathsComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    // 按程序集简单名查找元数据。
    private readonly FrozenDictionary<string, Metadata> _nameMapping;

    // 按文件绝对路径查找同一份元数据。
    private readonly FrozenDictionary<string, Metadata> _fileMapping;

    // 当前程序集集合的唯一标识。
    internal Guid Id { get; } = Guid.NewGuid();

    // 创建当前集合时所用的父集合编号。直接扫描目录或读取文件时为 null。
    // 说明：只保留编号，避免新集合一直引用旧版本的文件内容。
    private readonly Guid? _parentId;

    // 用已有的程序集信息创建集合，并建立名称和路径索引。
    internal Assemblies(IEnumerable<Metadata> entries, Guid? parentId = null)
    {
        _parentId = parentId;
        _nameMapping = entries.ToFrozenDictionary(m => m.Identity.Name, NameComparer);
        _fileMapping = _nameMapping.Values.ToFrozenDictionary(m => m.Dll, PathsComparer);
    }

    // 集合中的程序集数量。
    public int Count => _nameMapping.Count;

    // 遍历集合中每个程序集的元数据。
    public IEnumerator<Metadata> GetEnumerator()
    {
        return _nameMapping.Values.AsEnumerable().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // 按程序集简单名查找元数据，例如 Game.Player。找不到时返回 null。
    public Metadata? Get(string name)
    {
        return _nameMapping.GetValueOrDefault(name);
    }

    // 按文件的绝对路径查找元数据，找不到时返回 null。
    // 说明：查找时不再读取磁盘。
    public Metadata? GetByFile(string file)
    {
        return _fileMapping.GetValueOrDefault(Paths.Absolute(file));
    }

    // 读取指定文件中的程序集信息，创建 Assemblies 实例。
    // 注意：请传入托管程序集的绝对路径。同一路径只读取一次。
    public static Assemblies FromFiles(IEnumerable<string> files)
    {
        return new Assemblies(ReadFiles(files));
    }

    // 扫描集合中的所有程序集，返回它们声明的类型。
    // 说明：使用 MetadataLoadContext 读取元数据，不执行程序集中的代码。
    // 注意：释放扫描结果后，不要再使用其中的 Type 对象。
    public TypeSnapshot ScanTypes()
    {
        return TypeScanner.Scan(this, null);
    }

    // 扫描指定文件中的类型声明，返回类型集合。省略文件列表时扫描全部程序集。
    // 说明：传入 problems 后，遇到读取错误会记录原因并继续扫描。
    internal TypeSnapshot ScanTypes(IEnumerable<string>? files, List<string>? problems = null)
    {
        return TypeScanner.Scan(this, files, problems);
    }

    // 为指定的入口程序集和它的依赖创建独立的装载环境。
    // 说明：entry 是程序集简单名。需要复用已有的契约类型时，用 shared 指定它们所在的程序集。
    // 注意：请用 using 管理返回的环境。
    public AssemblyContext CreateContext(string name, string entry, params Assembly[] shared)
    {
        var root = Find(entry);
        var plan = AssemblyPlan.FromSnapshot(this, [root.Dll], shared);
        if (!plan.IsPrivate(entry)) throw new FileLoadException($"Entry must be a private assembly: {entry}");
        return plan.CreateContext(name);
    }

    // 按简单名获取程序集的元数据。找不到时抛出异常。
    internal Metadata Find(string name)
    {
        return Get(name) ?? throw new FileLoadException($"Unknown assembly: {name}");
    }

    // 根据新增、更新和删除的程序集创建新集合，原集合保持不变。
    // 说明：files 传新增或更新文件的绝对路径，removed 传要删除的程序集简单名。
    public Assemblies Update(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        var entries = new Dictionary<string, Metadata>(_nameMapping, NameComparer);
        foreach (var name in removed ?? [])
            if (!entries.Remove(name))
                throw new FileLoadException($"Unknown assembly: {name}");

        foreach (var meta in ReadFiles(files))
            entries[meta.Identity.Name] = ReuseIfUnchanged(meta);

        return new Assemblies(entries.Values, Id);
    }

    // 逐个读取指定文件的元数据，拒绝程序集名相同的不同文件。
    private static IEnumerable<Metadata> ReadFiles(IEnumerable<string> files)
    {
        var names = new HashSet<string>(NameComparer);
        foreach (var path in files.Select(Paths.Absolute).Distinct(PathsComparer))
        {
            var meta = Metadata.Read(path);
            if (!names.Add(meta.Identity.Name))
                throw new FileLoadException($"Duplicate assembly: {meta.Identity.Name}");
            yield return meta;
        }
    }

    // 路径和内容都没变时返回原记录，否则返回新记录。
    // 说明：编译后再修改文件，模块编号可能不变，不能只比较编号。
    private Metadata ReuseIfUnchanged(Metadata meta)
    {
        var previous = Get(meta.Identity.Name);
        if (previous is null || !PathsComparer.Equals(previous.Dll, meta.Dll)) return meta;
        return previous.SameContent(meta) ? previous : meta;
    }

    // 校验当前集合的依赖，并用它替换调用方持有的原集合。
    // 注意：如果 active 已经不是父集合，返回 false。依赖校验失败时抛出异常，active 保持不变。
    internal bool TryPublish(ref Assemblies active)
    {
        var original = Volatile.Read(ref active);
        if (_parentId != original.Id) return false;
        foreach (var old in original)
        {
            var name = old.Identity.Name;
            if (Defaults.IsFrameworkName(name) && !ReferenceEquals(Get(name), old))
                throw new FileLoadException($"Cannot replace default assembly: {name}");
        }

        foreach (var name in _nameMapping.Keys)
            if (Defaults.IsFrameworkName(name) && original.Get(name) is null)
                throw new FileLoadException($"Reserved assembly: {name}");

        AssemblyPlan.FromSnapshot(this, _fileMapping.Keys);
        return ReferenceEquals(Interlocked.CompareExchange(ref active, this, original), original);
    }
}
