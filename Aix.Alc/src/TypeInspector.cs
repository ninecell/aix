using System.Reflection;

namespace Aix.Alc;

// 在同一份程序集内容上查询类型及声明，保证本次查询中的类型身份一致。
// 说明：扫描得到的 Type 只描述元数据，不能用来创建实例。
// 注意：所有查询和反射操作结束后再释放检查器，释放后不要继续使用其中的 Type 对象。
public sealed partial class TypeInspector : IDisposable
{
    // 读取和解析类型声明所用的元数据上下文。
    private MetadataLoadContext? _context;

    // 解析依赖并记录每个程序集的文件来源。
    private readonly Resolver _resolver;
    // 只包含显式扫描的目标。解析基类或特性时读取的其他程序集不会成为查询目标。
    private IReadOnlyCollection<AssemblyImage>? _targets;
    // 只保存已读取的类型。同一映像在不同查询中的类型身份不同，不能跨检查器缓存。
    private readonly Dictionary<AssemblyImage, ArraySegment<Type>> _types = new(ReferenceEqualityComparer.Instance);
    // 保护按需读取和合并时对各程序集类型范围的更新。
    private readonly Lock _gate = new();
    // 首次访问 Types 时才合并，按特性查询或单独调用 Scan 不需要这份数组。
    private Type[]? _items;

    // 创建独立的元数据查询环境，未指定目标时直接复用集合，不逐个读取类型。
    internal TypeInspector(Assemblies assemblies, IReadOnlyCollection<AssemblyImage>? targets = null)
    {
        _targets = targets ?? assemblies;
        _resolver = new Resolver(assemblies);
        try { _context = new MetadataLoadContext(_resolver); }
        catch
        {
            _resolver.Dispose();
            throw;
        }
    }

    /// <summary>立即读取检查范围内的全部类型。读取失败时抛出异常，已读取的类型可在本次检查中复用。</summary>
    public void Scan()
    {
        lock (_gate) ReadAll();
    }

    // 本次查询允许枚举的目标文件，释放后不可访问。
    private IReadOnlyCollection<AssemblyImage> Targets => _targets ?? throw new ObjectDisposedException(nameof(TypeInspector));
    // 解析类型时共用的元数据上下文，释放后不可访问。
    private MetadataLoadContext Context => _context ?? throw new ObjectDisposedException(nameof(TypeInspector));

    // 列表创建后只通过检查器取得合并结果，释放后不再允许访问。
    private Type[] Items => Volatile.Read(ref _items) ?? throw new ObjectDisposedException(nameof(TypeInspector));

    // 在明确需要全部类型时，按目标数量一次预留缓存空间。
    private int ReadAll()
    {
        var targets = Targets;
        _types.EnsureCapacity(targets.Count);
        var count = 0;
        foreach (var image in targets) count = checked(count + ReadTypes(image).Count);
        return count;
    }

    // 按目标顺序合并类型，各映像的缓存随后共用这份数组。
    private Type[] CollectTypes()
    {
        var count = ReadAll();
        var items = new Type[count];
        var offset = 0;
        foreach (var image in Targets)
        {
            var types = _types[image];
            types.CopyTo(items, offset);
            _types[image] = new ArraySegment<Type>(items, offset, types.Count);
            offset += types.Count;
        }
        return items;
    }

    // 只缓存读取成功的结果，避免将汇总过的错误误当作空程序集。
    private ArraySegment<Type> ReadTypes(AssemblyImage image, List<string>? problems = null)
    {
        if (_types.TryGetValue(image, out var cached)) return cached;
        try
        {
            var types = new ArraySegment<Type>(_resolver.Load(Context, image).GetTypes());
            _types.Add(image, types);
            return types;
        }
        catch (Exception e) when (problems is not null && e is not OutOfMemoryException and not ObjectDisposedException)
        {
            var reason = e is ReflectionTypeLoadException load
                ? string.Join("; ", load.LoaderExceptions.OfType<Exception>().Select(x => x.Message).Distinct())
                : (e.InnerException ?? e).Message;
            problems.Add($"cannot load types of '{image.Dll}': {reason}");
            return ArraySegment<Type>.Empty;
        }
    }

    // 获取指定类型所属程序集的原始文件路径。
    // 注意：只能传入本次扫描得到或解析出的类型。
    public string SourceFile(Type type)
    {
        ObjectDisposedException.ThrowIf(_context is null, this);
        ArgumentNullException.ThrowIfNull(type);
        return _resolver.SourceFile(type.Assembly)
            ?? throw new ArgumentException("Type does not belong to this inspector.", nameof(type));
    }

    // 查找类型 T 在本次扫描中的对应类型，用于判断继承关系或匹配注解。
    public Type Resolve<T>()
    {
        return Resolve(typeof(T));
    }

    // 将运行时类型转换为本次扫描中可用于比较的元数据类型。
    // 注意：找不到对应的程序集或类型时抛出异常。
    public Type Resolve(Type type)
    {
        lock (_gate)
        {
            return Context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, true)!;
        }
    }

    // 从本次扫描结果中筛选符合条件的类型，按扫描顺序返回新数组。
    // 注意：数组中的类型仍依赖本次扫描，释放检查器后不能继续使用。
    public Type[] FindAll(Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return [.. Types.Where(predicate)];
    }

    // 释放本次扫描占用的文件、内存流和类型缓存。
    public void Dispose()
    {
        MetadataLoadContext? context;
        lock (_gate)
        {
            context = _context;
            if (context is null) return;
            _context = null;
            _targets = null;
            _types.Clear();
            Volatile.Write(ref _items, null);
        }
        try { context.Dispose(); }
        finally { _resolver.Dispose(); }
    }
}
