using System.Collections;
using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

// 一次类型扫描的结果，用于检查类型声明、判断继承关系和查找类型所在的文件。
// 说明：扫描得到的 Type 只描述元数据，不能用来创建实例。
// 注意：释放扫描结果后，不要再使用其中的 Type 对象。
public sealed class TypeSnapshot : IReadOnlyList<Type>, IDisposable
{
    // 读取和解析类型声明所用的元数据上下文。
    private MetadataLoadContext? _context;

    // 解析依赖并记录每个程序集的文件来源。
    private readonly TypeScanner.AssemblyResolver _resolver;
    // 只包含显式扫描的目标。解析基类或特性时读取的其他程序集不会成为查询目标。
    private Source[]? _sources;
    // 保护按需读取和合并时对各程序集类型范围的更新。
    private readonly Lock _gate = new();
    // 首次需要按下标访问或遍历全部类型时才合并，按特性查询不需要这份数组。
    private Type[]? _items;

    // 一个目标文件在当前快照中的类型范围。独立路径扫描没有预先读取的文件元数据。
    internal sealed class Source(Metadata? file, Type[]? types = null)
    {
        internal Metadata? File { get; } = file;
        internal ArraySegment<Type> Types { get; set; } = types is null ? default : new ArraySegment<Type>(types);
    }

    // 接管扫描上下文及目标文件，保留每个文件对应的类型范围。
    internal TypeSnapshot(MetadataLoadContext context, TypeScanner.AssemblyResolver resolver, Source[] sources)
    {
        _context = context;
        _resolver = resolver;
        _sources = sources;
    }

    // 本次查询允许枚举的目标文件，释放后不可访问。
    private Source[] Sources => _sources ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
    // 解析类型时共用的元数据上下文，释放后不可访问。
    private MetadataLoadContext Context => _context ?? throw new ObjectDisposedException(nameof(TypeSnapshot));

    // 合并类型时也会更新各文件的范围，并发读取同一快照时只合并一次。
    private Type[] Items
    {
        get
        {
            if (Volatile.Read(ref _items) is { } items) return items;
            lock (_gate)
            {
                if (_items is null) Volatile.Write(ref _items, CollectTypes());
                return _items;
            }
        }
    }

    // 按文件顺序合并全部类型，各文件随后只保留指向同一数组的范围。
    private Type[] CollectTypes()
    {
        var sources = Sources;
        var items = new Type[sources.Sum(source => ReadTypes(source).Count)];
        var offset = 0;
        foreach (var source in sources)
        {
            var types = ReadTypes(source);
            types.CopyTo(items, offset);
            source.Types = new ArraySegment<Type>(items, offset, types.Count);
            offset += types.Count;
        }
        return items;
    }

    // 多次查询复用同一批类型，只有未读取的目标文件才需要调用 GetTypes。
    private ArraySegment<Type> ReadTypes(Source source)
    {
        if (source.Types.Array is not null) return source.Types;
        // 独立路径扫描已在打开快照时读取类型，只有登记过文件内容的来源才支持延迟读取。
        var loaded = _resolver.Load(Context, source.File!).GetTypes();
        source.Types = new ArraySegment<Type>(loaded);
        return source.Types;
    }

    // 本次扫描找到的类型数量。
    public int Count => Items.Length;
    // 按索引获取扫描到的类型。
    public Type this[int index] => Items[index];

    // 获取指定类型所属程序集的原始文件路径。
    // 注意：只能传入本次扫描得到或解析出的类型。
    public string SourceFile(Type type)
    {
        ObjectDisposedException.ThrowIf(_context is null, this);
        ArgumentNullException.ThrowIfNull(type);
        return _resolver.Sources.TryGetValue(type.Assembly, out var file)
            ? file
            : throw new ArgumentException("Type does not belong to this snapshot.", nameof(type));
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
        return Context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, true)!;
    }

    // 从本次扫描结果中筛选符合条件的类型，按扫描顺序返回新数组。
    // 注意：数组中的类型仍依赖本次扫描，释放扫描结果后不能继续使用。
    public Type[] FindAll(Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return [.. this.Where(predicate)];
    }

    // 按特性筛选目标程序集，再读取其中声明的类型，不因之前的查询改变范围。
    private IEnumerable<Type> Candidates(Type attribute, HandleKind target)
    {
        var assemblyName = attribute.Assembly.GetName().Name;
        foreach (var source in Sources)
        {
            if (source.File is { } file && !file.MayDeclareAttribute(attribute, target, assemblyName)) continue;
            ArraySegment<Type> types;
            lock (_gate) types = ReadTypes(source);
            foreach (var type in types) yield return type;
        }
    }

    // 查找直接声明了指定特性的类型及其特性数据，不执行特性构造函数。
    internal IReadOnlyList<(Type Type, CustomAttributeData Attribute)> TypesWithAttribute<T>() where T : Attribute
    {
        var attribute = Resolve<T>();
        return Match(Candidates(attribute, HandleKind.TypeDefinition), attribute, typeof(T));
    }

    // 查找直接声明了指定特性的方法及其特性数据，不执行特性构造函数。
    // 说明：保留非公开方法和实例方法，由调用方判断签名是否有效。
    internal IReadOnlyList<(MethodInfo Method, CustomAttributeData Attribute)> MethodsWithAttribute<T>() where T : Attribute
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance;
        var attribute = Resolve<T>();
        var methods = Candidates(attribute, HandleKind.MethodDefinition).SelectMany(type => type.GetMethods(flags));
        return Match(methods, attribute, typeof(T));
    }

    // 按元数据类型身份匹配特性。只返回命中的声明，避免未遍历完的查询保留整个程序集集合。
    private static List<(T, CustomAttributeData)> Match<T>(IEnumerable<T> members, Type attribute, Type definition)
        where T : MemberInfo
    {
        var matches = new List<(T, CustomAttributeData)>();
        foreach (var member in members)
        {
            var found = false;
            foreach (var data in member.GetCustomAttributesData())
            {
                if (data.AttributeType != attribute) continue;
                if (found && definition.GetCustomAttribute<AttributeUsageAttribute>()?.AllowMultiple != true)
                    throw new AmbiguousMatchException($"Duplicate {attribute.FullName} on {member.Name}");
                matches.Add((member, data));
                found = true;
            }
        }
        return matches;
    }

    // 按扫描顺序遍历类型。
    public IEnumerator<Type> GetEnumerator()
    {
        return new Enumerator(this);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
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
            _sources = null;
            Volatile.Write(ref _items, null);
        }
        context.Dispose();
        _resolver.Dispose();
    }

    // 按索引遍历扫描结果，避免释放扫描结果后枚举器仍持有整个类型数组。
    private sealed class Enumerator(TypeSnapshot snapshot) : IEnumerator<Type>
    {
        private int _index = -1;

        // 当前遍历到的类型。
        public Type Current => (uint)_index < (uint)snapshot.Count
            ? snapshot[_index]
            : throw new InvalidOperationException("Enumerator is not positioned on a type.");

        object IEnumerator.Current => Current;

        // 移到下一个类型。没有更多类型时返回 false。
        public bool MoveNext()
        {
            var count = snapshot.Count;
            if (_index < count) _index++;
            return _index < count;
        }

        // 回到第一个类型之前，以便重新遍历。
        public void Reset()
        {
            _index = -1;
        }

        public void Dispose()
        {
        }
    }
}
