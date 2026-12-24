using System.Collections.Frozen;
using Aix.Utils;

namespace Aix.Alc;

// 一代完整的程序集选择。相邻两代只共享未变的条目，不保留上一张表。
public sealed class AssemblyRegistry
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer PathsComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // 同一代可以同时准备多个候选，不能只按代次判断谁是它们的上一版。
    internal Guid Id { get; } = Guid.NewGuid();
    private readonly Guid? _baseline;
    private readonly FrozenDictionary<string, Metadata> _files;

    private AssemblyRegistry(IEnumerable<Metadata> entries, long generation, Guid? baseline)
    {
        Generation = generation;
        _baseline = baseline;
        Entries = entries.ToFrozenDictionary(m => m.Identity.Name, Names);
        _files = Entries.Values.ToFrozenDictionary(m => m.Dll, PathsComparer);
    }

    public static AssemblyRegistry Current => Metadata.Current;
    public long Generation { get; }
    public IReadOnlyDictionary<string, Metadata> Entries { get; }
    public Metadata? Get(string name) => Entries.GetValueOrDefault(name);
    public Metadata? GetByFile(string file) => _files.GetValueOrDefault(Paths.Absolute(file));

    // 独立选取的文件不进全局名册，也不能直接发布。
    public static AssemblyRegistry FromFiles(IEnumerable<string> files) =>
        new(Read(files), 0, null);

    private static IEnumerable<Metadata> Read(IEnumerable<string> files)
    {
        var names = new HashSet<string>(Names);
        foreach (var path in files.Select(Paths.Absolute).Distinct(PathsComparer))
        {
            var meta = Metadata.Read(path, false);
            if (!names.Add(meta.Identity.Name))
                throw new FileLoadException($"Duplicate assembly: {meta.Identity.Name}");
            yield return meta;
        }
    }

    // 只读取明确给出的新增或更新文件。删除按简单名指定，不从磁盘是否存在推断。
    public AssemblyRegistry Prepare(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        var entries = new Dictionary<string, Metadata>(Entries, Names);
        foreach (var name in removed ?? [])
            if (!entries.Remove(name)) throw new FileLoadException($"Unknown assembly: {name}");

        foreach (var meta in Read(files))
        {
            var name = meta.Identity.Name;
            var previous = Get(name);
            if (previous is not null && PathsComparer.Equals(previous.Dll, meta.Dll) && previous.SameContent(meta))
                entries[name] = previous;
            else
                entries[name] = meta;
        }
        var paths = new HashSet<string>(PathsComparer);
        foreach (var entry in entries.Values)
            if (!paths.Add(entry.Dll)) throw new FileLoadException($"Conflicting assembly path: {entry.Dll}");
        return Next(entries.Values);
    }

    internal AssemblyRegistry Next(IEnumerable<Metadata> entries) => new(entries, Generation + 1, Id);
    internal bool Follows(AssemblyRegistry current) => _baseline == current.Id;

    // 不提交即取消。先在锁外检查整代，再在发布锁内复核基线。
    internal bool TryPublish() => Metadata.TryPublish(this);

    internal void Validate(AssemblyRegistry current)
    {
        foreach (var (name, old) in current.Entries)
            if (Defaults.IsFrameworkName(name) && !ReferenceEquals(Get(name), old))
                throw new FileLoadException($"Cannot replace default assembly: {name}");
        foreach (var name in Entries.Keys)
            if (Defaults.IsFrameworkName(name) && current.Get(name) is null)
                throw new FileLoadException($"Reserved assembly: {name}");
        AssemblyPlan.FromSnapshot(this, _files.Keys);
    }
}
