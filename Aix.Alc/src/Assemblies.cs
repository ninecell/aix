using System.Collections;
using System.Collections.Frozen;
using Aix.Utils;

namespace Aix.Alc;

// 保存一组程序集映像，供类型扫描和装载使用。
// 说明：后续扫描和装载使用读取时的内容，不受磁盘文件被替换的影响。
public sealed partial class Assemblies : IReadOnlyCollection<AssemblyImage>
{
    // 按程序集名查找时忽略大小写。
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    // 文件路径在 Windows 上忽略大小写，在其他系统上区分大小写。
    internal static readonly StringComparer PathsComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    // 按程序集简单名查找程序集映像。
    private readonly FrozenDictionary<string, AssemblyImage> _nameMapping;

    // 按文件绝对路径查找同一份程序集映像。
    private readonly FrozenDictionary<string, AssemblyImage> _fileMapping;

    // 获取当前进程登记的程序集集合。未登记时抛出异常。
    // 注意：发布新集合不会改变已创建环境的装载计划。
    public static Assemblies Current => ProcessAssemblies.Current;

    // 用已有的程序集信息创建集合，按程序集简单名建立索引。
    internal Assemblies(IEnumerable<AssemblyImage> entries)
        : this(entries.ToDictionary(image => image.Identity.Name, NameComparer))
    {
    }

    // 冻结已有的名称索引，并为同一批程序集建立路径索引。
    private Assemblies(Dictionary<string, AssemblyImage> entries)
    {
        _nameMapping = entries.ToFrozenDictionary(NameComparer);
        _fileMapping = _nameMapping.Values.ToFrozenDictionary(image => image.Dll, PathsComparer);
    }

    // 集合中的程序集数量。
    public int Count => _nameMapping.Count;

    // 遍历集合中的程序集映像。
    public IEnumerator<AssemblyImage> GetEnumerator()
    {
        return _nameMapping.Values.AsEnumerable().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // 按程序集简单名查找程序集映像，例如 Game.Player。找不到时返回 null。
    public AssemblyImage? Get(string name)
    {
        return _nameMapping.GetValueOrDefault(name);
    }

    // 按文件的绝对路径查找程序集映像，找不到时返回 null。
    // 说明：查找时不再读取磁盘。
    public AssemblyImage? GetByFile(string file)
    {
        return _fileMapping.GetValueOrDefault(Paths.Absolute(file));
    }

    // 读取指定的程序集文件，返回包含文件内容和元数据的集合。
    // 注意：文件路径必须是绝对路径。同一路径只读取一次，不同文件声明同一程序集名时抛出异常。
    public static Assemblies FromFiles(IEnumerable<string> files)
    {
        return new Assemblies(ReadFiles(files));
    }

    /// <summary>创建类型检查器，按需读取集合中所有程序集的类型声明，不执行程序集中的代码。</summary>
    /// <remarks>用完后释放检查器。需要立即读取全部类型时调用 <see cref="TypeInspector.Scan"/>。</remarks>
    public TypeInspector CreateTypeInspector()
    {
        return new TypeInspector(this);
    }

    /// <summary>创建只检查指定程序集的类型检查器，集合中的其他程序集仍可用于解析依赖。</summary>
    /// <param name="assemblyNames">程序集简单名，忽略大小写，按首次出现的顺序去重。空列表不检查任何类型。</param>
    /// <remarks>名称不存在时抛出异常。用完后释放检查器。</remarks>
    public TypeInspector CreateTypeInspector(IEnumerable<string> assemblyNames)
    {
        ArgumentNullException.ThrowIfNull(assemblyNames);
        var targets = new List<AssemblyImage>();
        var seen = new HashSet<string>(NameComparer);
        foreach (var name in assemblyNames)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (seen.Add(name)) targets.Add(Find(name));
        }
        return new TypeInspector(this, targets);
    }

    /// <summary>为入口程序集和它的依赖创建独立的装载环境。用完后请释放该环境。</summary>
    /// <param name="contextName">用于诊断的环境名，例如 Agent:1001。允许重名，不是文件路径。</param>
    /// <param name="assemblyName">入口程序集的简单名，例如 Game.Agent，不带目录和 .dll 后缀。</param>
    /// <param name="shared">允许复用的程序集来源，只借用入口及其私有依赖实际引用的项。</param>
    /// <example><code>using var context = assemblies.CreateContext("Agent:1001", "Game.Agent");</code></example>
    public AssemblyContext CreateContext(string contextName, string assemblyName, params AssemblyExport[] shared)
    {
        return Plan(assemblyName, shared).CreateContext(contextName);
    }

    /// <summary>为指定入口生成可重复创建独立环境的装载计划。</summary>
    /// <param name="assemblyName">要独立装载的入口程序集简单名，不带目录和 .dll 后缀。</param>
    /// <param name="shared">由 AssemblyExport.FromDefault 或 AssemblyContext.Export 取得的程序集导出描述。</param>
    /// <remarks>入口必须由新环境独立装载。生成计划时不借用共享来源，创建环境时所需来源仍须可用。</remarks>
    public AssemblyPlan Plan(string assemblyName, params AssemblyExport[] shared)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        var root = Find(assemblyName);
        return new AssemblyPlan.Builder(this, shared).Plan(root);
    }

    // 按简单名获取程序集映像。找不到时抛出异常。
    internal AssemblyImage Find(string name)
    {
        return Get(name) ?? throw new FileLoadException($"Unknown assembly: {name}");
    }

    // 根据新增、更新和删除的程序集创建新集合，原集合保持不变。
    // 说明：先按 removed 中的程序集简单名删除，再读取 files 中的绝对路径，按程序集名新增或替换。
    // 注意：此方法不改变进程的当前集合。
    public Assemblies Update(IEnumerable<string> files, IEnumerable<string>? removed = null)
    {
        var entries = new Dictionary<string, AssemblyImage>(_nameMapping, NameComparer);
        foreach (var name in removed ?? [])
            if (!entries.Remove(name))
                throw new FileLoadException($"Error while update assemblies: unknown assembly: {name} to remove");

        foreach (var image in ReadFiles(files))
            entries[image.Identity.Name] = ReuseIfUnchanged(image);

        return new Assemblies(entries);
    }

    // 逐个读取指定文件的程序集映像，拒绝程序集名相同的不同文件。
    private static IEnumerable<AssemblyImage> ReadFiles(IEnumerable<string> files)
    {
        var names = new HashSet<string>(NameComparer);
        foreach (var path in files.Select(Paths.Absolute).Distinct(PathsComparer))
        {
            var image = AssemblyImage.Read(path);
            if (!names.Add(image.Identity.Name))
                throw new FileLoadException($"Duplicate assembly: {image.Identity.Name}");
            yield return image;
        }
    }

    // 路径和内容都没变时返回原记录，否则返回新记录。
    // 说明：编译后再修改文件，模块编号可能不变，不能只比较编号。
    private AssemblyImage ReuseIfUnchanged(AssemblyImage image)
    {
        var previous = Get(image.Identity.Name);
        if (previous is null || !PathsComparer.Equals(previous.Dll, image.Dll)) return image;
        return previous.SameContent(image) ? previous : image;
    }
}
