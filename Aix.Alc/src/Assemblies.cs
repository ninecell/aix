using System.Collections;
using System.Collections.Frozen;
using System.Reflection.Metadata;
using Aix.Utils;

namespace Aix.Alc;

// 保存一组程序集的元数据和文件内容，供类型扫描和装载使用。
// 说明：后续扫描和装载使用读取时的内容，不受磁盘文件被替换的影响。
public sealed partial class Assemblies : IReadOnlyCollection<Metadata>
{
    // 按程序集名查找时忽略大小写。
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    // 文件路径在 Windows 上忽略大小写，在其他系统上区分大小写。
    internal static readonly StringComparer PathsComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    // 按程序集简单名查找元数据。
    private readonly FrozenDictionary<string, Metadata> _nameMapping;

    // 按文件绝对路径查找同一份元数据。
    private readonly FrozenDictionary<string, Metadata> _fileMapping;

    // 获取当前进程登记的程序集集合。未登记时抛出异常。
    // 注意：发布新集合不会改变已创建环境的装载计划。
    public static Assemblies Current => ProcessAssemblies.Current;

    // 用已有的程序集信息创建集合，并建立名称和路径索引。
    internal Assemblies(IEnumerable<Metadata> entries)
    {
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

    // 读取指定的程序集文件，返回包含文件内容和元数据的集合。
    // 注意：文件路径必须是绝对路径。同一路径只读取一次，不同文件声明同一程序集名时抛出异常。
    public static Assemblies FromFiles(IEnumerable<string> files)
    {
        return new Assemblies(ReadFiles(files));
    }

    // 打开一次按需查询，供多种声明查找共用同一份程序集内容和类型身份。
    // 注意：用完后释放查询结果。读取全部类型时仍会扫描整个集合。
    internal TypeSnapshot InspectTypes()
    {
        return TypeScanner.Open(this);
    }

    // 扫描可能在类型上使用指定特性的程序集，供需要逐类型检查并汇总错误的调用方使用。
    // 说明：筛选不要求特性所在的程序集已加载。未入选的文件仍可用于解析依赖。
    internal TypeSnapshot ScanCandidates<T>(List<string> problems) where T : Attribute
    {
        var attribute = typeof(T);
        var name = attribute.Assembly.GetName().Name;
        var files = this.Where(m => m.MayDeclareAttribute(attribute, HandleKind.TypeDefinition, name))
            .Select(m => m.Dll);
        return ScanTypes(files, problems);
    }

    // 扫描集合中的所有程序集，返回它们声明的类型。
    // 说明：使用 MetadataLoadContext 读取元数据，不执行程序集中的代码。
    // 注意：释放扫描结果后，不要再使用其中的 Type 对象。
    public TypeSnapshot ScanTypes()
    {
        return TypeScanner.Scan(this, null);
    }

    // 扫描集合中指定文件的类型声明。files 为 null 时扫描全部程序集，传空列表时不扫描。
    // 说明：传入 problems 后，遇到读取错误会记录原因并继续扫描。
    internal TypeSnapshot ScanTypes(IEnumerable<string>? files, List<string>? problems = null)
    {
        return TypeScanner.Scan(this, files, problems);
    }

    /// <summary>为入口程序集和它的依赖创建独立的装载环境。用完后请释放该环境。</summary>
    /// <param name="contextName">用于诊断的环境名，例如 Agent:1001。允许重名，不是文件路径。</param>
    /// <param name="assemblyName">入口程序集的简单名，例如 Game.Agent，不带目录和 .dll 后缀。</param>
    /// <param name="shared">允许复用的程序集来源，只借用入口及其私有依赖实际引用的项。</param>
    /// <example><code>using var context = assemblies.CreateContext("Agent:1001", "Game.Agent");</code></example>
    public AssemblyContext CreateContext(string contextName, string assemblyName, params AssemblySource[] shared)
    {
        return Plan(assemblyName, shared).CreateContext(contextName);
    }

    /// <summary>为指定入口生成可重复创建独立环境的装载计划。</summary>
    /// <param name="assemblyName">要独立装载的入口程序集简单名，不带目录和 .dll 后缀。</param>
    /// <param name="shared">由 AssemblySource.FromDefault 或 AssemblyContext.Export 取得的共享来源。</param>
    /// <remarks>入口必须由新环境独立装载。生成计划时不借用共享来源，创建环境时所需来源仍须可用。</remarks>
    public AssemblyPlan Plan(string assemblyName, params AssemblySource[] shared)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        var plan = AssemblyPlan.FromSnapshot(this, [Find(assemblyName).Dll], shared);
        if (!plan.IsPrivate(assemblyName))
            throw new FileLoadException($"Entry must be a private assembly: {assemblyName}");
        return plan;
    }

    // 按简单名获取程序集的元数据。找不到时抛出异常。
    internal Metadata Find(string name)
    {
        return Get(name) ?? throw new FileLoadException($"Unknown assembly: {name}");
    }

    // 根据新增、更新和删除的程序集创建新集合，原集合保持不变。
    // 说明：先按 removed 中的程序集简单名删除，再读取 files 中的绝对路径，按程序集名新增或替换。
    // 注意：此方法不改变进程的当前集合。
    public Assemblies Update(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        var entries = new Dictionary<string, Metadata>(_nameMapping, NameComparer);
        foreach (var name in removed ?? [])
            if (!entries.Remove(name))
                throw new FileLoadException($"Unknown assembly: {name}");

        foreach (var meta in ReadFiles(files))
            entries[meta.Identity.Name] = ReuseIfUnchanged(meta);

        return new Assemblies(entries.Values);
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
}
