using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 指定一个装载环境使用哪些程序集，以及每个程序集从哪里加载。
// 说明：多个环境可以复用同一份计划，各自加载独立的私有程序集实例。
public sealed partial class AssemblyPlan
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    // 装载器自身及其依赖的程序集名称，由默认环境提供。
    private static readonly Lazy<HashSet<string>> Infrastructure = new(FindInfrastructure);

    // 当前计划要独立加载的程序集，按简单名查找。
    private readonly Dictionary<string, AssemblyImage> _private = new(NoCase);
    // 私有程序集的文件路径与简单名的对应关系。
    private readonly Dictionary<string, string> _names = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    // 本计划选定的共享程序集及其来源。创建环境时才实际借用。
    private readonly Dictionary<string, AssemblyExport> _shared = new(NoCase);

    private AssemblyPlan() { }

    /// <summary>创建独立环境，按需加载私有程序集并复用计划指定的共享来源。</summary>
    /// <param name="contextName">用于诊断的环境名，允许重名。</param>
    /// <remarks>创建时借用计划选定的共享来源。提供方已停止接受借用时，创建失败。</remarks>
    public AssemblyContext CreateContext(string contextName)
    {
        return ContextRegistry.Create(this, ContextRegistry.NewIdentity(contextName), allowSharing: true);
    }

    // 按简单名取得计划中的私有程序集映像，名称不存在或属于共享来源时抛出异常。
    internal AssemblyImage Owned(string name)
    {
        return _private.TryGetValue(name, out var image)
            ? image
            : throw new FileLoadException($"Assembly not owned by this context: {name}");
    }

    // 判断指定程序集是否由本环境独立加载。
    internal bool IsPrivate(string name) => _private.ContainsKey(name);

    // 判断两份计划能否复用同一运行环境，不比较部署路径或未使用的导出。
    // 注意：即使文件内容相同，换了共享提供方也可能改变运行时类型身份。
    internal bool IsEquivalentTo(AssemblyPlan other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (_private.Count != other._private.Count || _shared.Count != other._shared.Count) return false;
        foreach (var (name, image) in _private)
            if (!other._private.TryGetValue(name, out var next) ||
                !ReferenceEquals(image, next) && !image.SameContent(next)) return false;
        foreach (var (name, export) in _shared)
            if (!other._shared.TryGetValue(name, out var next) ||
                export.ContextId != next.ContextId || export.Mvid != next.Mvid) return false;
        return true;
    }

    // 找出必须由默认环境提供的 Aix.Alc 及其各级依赖的简单名。
    // 说明：.NET 运行时程序集由 RuntimeAssets 单独识别。
    private static HashSet<string> FindInfrastructure()
    {
        var root = typeof(ContextRegistry).Assembly;
        var names = new HashSet<string>(NoCase) { root.GetName().Name! };
        var pending = new Queue<AssemblyName>(root.GetReferencedAssemblies());
        while (pending.TryDequeue(out var reference))
        {
            var name = reference.Name!;
            if (RuntimeAssets.Contains(name) || !names.Add(name)) continue;
            if (!Defaults.IsFrameworkName(name)) throw new FileLoadException($"Missing loader dependency: {name}");
            foreach (var child in LoadDefault(reference).GetReferencedAssemblies()) pending.Enqueue(child);
        }
        return names;
    }

    // 判断指定名称是否属于 .NET 运行时或装载器的基础程序集。
    internal static bool IsDefault(string name) => RuntimeAssets.Contains(name) || Infrastructure.Value.Contains(name);

    // 从默认环境加载程序集，核对来源和程序集标识。
    private static Assembly LoadDefault(AssemblyName request)
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyName(request);
        if (AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
            throw new FileLoadException($"Default assembly mismatch: {request}");
        CheckIdentity(request, assembly.GetName());
        return assembly;
    }

    // 检查所有私有程序集的直接依赖是否齐全、版本是否兼容。
    private void Validate()
    {
        foreach (var image in _private.Values)
        foreach (var reference in image.Refs)
        {
            var name = reference.Name!;
            var actual = _private.GetValueOrDefault(name)?.Name ?? _shared.GetValueOrDefault(name)?.Name;
            if (actual is not null) CheckIdentity(reference.ToAssemblyName(), actual);
            else if (IsDefault(name) && Defaults.IsFrameworkName(name)) LoadDefault(reference.ToAssemblyName());
            else throw new FileLoadException($"Missing dependency '{name}' of '{image.Identity.Name}'");
        }
    }

    // 检查程序集名称是否匹配、版本是否满足最低要求，以及请求指定的公钥令牌是否一致。
    internal static void CheckIdentity(AssemblyName request, AssemblyName actual)
    {
        var token = request.GetPublicKeyToken();
        if (!NoCase.Equals(request.Name, actual.Name) || actual.Version < request.Version ||
            (token is { Length: > 0 } && !token.SequenceEqual(actual.GetPublicKeyToken() ?? [])))
            throw new FileLoadException($"Assembly mismatch: '{request}' resolved to '{actual}'");
    }

    // 提取计划内的私有映像和共享导出信息，不触发实际装载或借用。
    internal IReadOnlyList<AssemblyInfo> Describe(long owner)
    {
        var items = new List<AssemblyInfo>(_private.Count + _shared.Count);
        foreach (var (name, image) in _private)
            items.Add(new AssemblyInfo(name, image.Identity.Version?.ToString() ?? "", image.Mvid, owner));
        foreach (var (name, export) in _shared)
            items.Add(new AssemblyInfo(name, export.Name.Version?.ToString() ?? "", export.Mvid, export.ContextId));
        return items.AsReadOnly();
    }

    // 列出本计划要借用的环境编号，不含无需借用的默认环境。
    internal IEnumerable<long> Sources => _shared.Values.Select(export => export.ContextId)
        .Where(id => id != ContextRegistry.DefaultId).Distinct();

    // 按简单名获取计划中的程序集标识，未列入计划时抛出异常。
    internal AssemblyName RequireName(string name)
    {
        if (_private.TryGetValue(name, out var image)) return image.Name;
        if (_shared.TryGetValue(name, out var shared)) return shared.Name;
        throw new FileLoadException($"Assembly not in plan: '{name}'");
    }

    // 按文件路径获取私有程序集的标识，未列入计划时抛出异常。
    internal AssemblyName RequireFile(string file)
    {
        if (!_names.TryGetValue(Path.GetFullPath(file), out var name))
            throw new FileLoadException($"Assembly not in plan: '{file}'");
        return _private[name].Name;
    }

    // 加载调用方指定的程序集，核对实际来源和模块版本后返回。
    // 说明：运行时可能直接返回缓存的实例，跳过依赖解析时的检查。
    internal Assembly LoadExplicit(AssemblyLoadContext context, AssemblyName request)
    {
        var assembly = context.LoadFromAssemblyName(request);
        CheckIdentity(request, assembly.GetName());
        var name = request.Name!;
        var source = AssemblyLoadContext.GetLoadContext(assembly);
        if (_private.TryGetValue(name, out var image))
        {
            if (source == context && assembly.ManifestModule.ModuleVersionId == image.Mvid) return assembly;
        }
        else if (_shared.TryGetValue(name, out var shared))
        {
            var matches = shared.ContextId == ContextRegistry.DefaultId
                ? source == AssemblyLoadContext.Default
                : source is AssemblyContext.Loader loader && loader.Owner.Id == shared.ContextId;
            if (matches && assembly.ManifestModule.ModuleVersionId == shared.Mvid) return assembly;
        }
        else if (IsDefault(name) && source == AssemblyLoadContext.Default) return assembly;
        throw new FileLoadException($"Loaded assembly does not match the plan: {request}");
    }

    // 从计划指定的提供方或默认环境取得共享依赖。
    internal Assembly LoadShared(AssemblyName request, IReadOnlyDictionary<long, ContextAccess> sources)
    {
        var name = request.Name!;
        if (_shared.TryGetValue(name, out var shared))
        {
            CheckIdentity(request, shared.Name);
            if (shared.ContextId == ContextRegistry.DefaultId) return LoadDefault(shared.Name);
            return sources[shared.ContextId].Resolve(name);
        }
        if (IsDefault(name)) return LoadDefault(request);
        throw new FileLoadException($"Assembly not declared: {request}");
    }
}
