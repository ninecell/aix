using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

// 一批程序集的文件内容和元数据。每次扫描或更新都返回独立的集合，不会改变已经创建的环境。
public sealed partial class Assemblies : IReadOnlyCollection<Metadata>
{
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    private static readonly StringComparer PathsComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly FrozenDictionary<string, Metadata> _nameMapping;
    private readonly FrozenDictionary<string, Metadata> _fileMapping;

    // 当前程序集集合的唯一标识。
    internal Guid Id { get; } = Guid.NewGuid();

    // Update 生成的新集合只保存原集合的 Id，不保留原集合本身。
    // 通过 Scan 或 FromFiles 独立创建时为 null。
    private readonly Guid? _parentId;

    internal Assemblies(IEnumerable<Metadata> entries, Guid? parentId = null)
    {
        _parentId = parentId;
        _nameMapping = entries.ToFrozenDictionary(m => m.Identity.Name, NameComparer);
        _fileMapping = _nameMapping.Values.ToFrozenDictionary(m => m.Dll, PathsComparer);
    }

    public int Count => _nameMapping.Count;

    public IEnumerator<Metadata> GetEnumerator()
    {
        return _nameMapping.Values.AsEnumerable().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // 用程序集简单名查找，例如 Game.Player。改动文件名不会改变程序集名。
    public Metadata? Get(string name)
    {
        return _nameMapping.GetValueOrDefault(name);
    }

    // 按读取时的绝对路径查找，不要求文件现在仍在磁盘上。
    public Metadata? GetByFile(string file)
    {
        return _fileMapping.GetValueOrDefault(Paths.Absolute(file));
    }

    // 指定文件时，每个文件都必须是可用的托管程序集。同一路径只读一次。
    public static Assemblies FromFiles(IEnumerable<string> files)
    {
        return new Assemblies(ReadFiles(files));
    }

    // 只读取声明，不执行业务代码。返回的类型只能在释放扫描结果之前使用。
    public TypeSnapshot ScanTypes()
    {
        return TypeScanner.Scan(this, null);
    }

    // 只扫描选中的入口，解析依赖时仍使用整个集合。
    internal TypeSnapshot ScanTypes(IEnumerable<string>? files, List<string>? problems = null)
    {
        return TypeScanner.Scan(this, files, problems);
    }

    // 用入口的简单名选择它和它的下行依赖。调用者负责释放环境，程序集在首次使用时才加载。
    // 插件需要与宿主使用同一个接口类型时，才传入定义该接口的程序集。
    public AssemblyContext CreateContext(string name, string entry, params Assembly[] shared)
    {
        var root = Find(entry);
        var plan = AssemblyPlan.FromSnapshot(this, [root.Dll], shared);
        if (!plan.IsPrivate(entry)) throw new FileLoadException($"Entry must be a private assembly: {entry}");
        return plan.CreateContext(name);
    }

    internal Metadata Find(string name)
    {
        return Get(name) ?? throw new FileLoadException($"Unknown assembly: {name}");
    }

    // files 是新增或更新的文件绝对路径，removed 是要删除的程序集简单名。
    // 未列出的程序集沿用原来的内容。返回新集合后，由调用者决定何时使用它。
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

    // 编译后再修改文件，模块编号可能不变。只有路径和内容都没变时才复用原记录。
    private Metadata ReuseIfUnchanged(Metadata meta)
    {
        var previous = Get(meta.Identity.Name);
        if (previous is null || !PathsComparer.Equals(previous.Dll, meta.Dll)) return meta;
        return previous.SameContent(meta) ? previous : meta;
    }

    // 整批切换时，先检查依赖，再替换调用者持有的版本。期间若已有更新，返回 false。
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
