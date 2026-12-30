using System.Collections;
using System.Reflection;

namespace Aix.Alc;

// 保存一次扫描得到的类型声明，支持按索引和条件查询。
// 注意：释放扫描结果后，不要再使用其中的 Type 对象。
public sealed class TypeSnapshot : IReadOnlyList<Type>, IDisposable
{
    // 读取和解析类型声明所用的元数据上下文。
    private MetadataLoadContext? _context;

    // 本次扫描得到的元数据类型，只能检查声明，不能直接创建实例。
    private Type[]? _items;

    // 解析依赖并记录每个程序集的文件来源。
    private readonly TypeScanner.AssemblyResolver _resolver;

    // 保存扫描到的类型，并接管读取元数据和解析依赖所用的资源。
    internal TypeSnapshot(MetadataLoadContext context, Type[] items, TypeScanner.AssemblyResolver resolver)
    {
        _context = context;
        _items = items;
        _resolver = resolver;
    }

    // 获取扫描结果，已释放时抛出异常。
    private Type[] Items => _items ?? throw new ObjectDisposedException(nameof(TypeSnapshot));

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
        var context = _context ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        return context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, true)!;
    }

    // 返回所有符合条件的类型。修改返回的数组不会改变扫描结果。
    public Type[] FindAll(Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return [.. this.Where(predicate)];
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
        _items = null;
        var context = _context;
        _context = null;
        context?.Dispose();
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
