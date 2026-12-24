using System.Collections;
using System.Reflection;

namespace Aix.Alc;

// 一次扫描的只读类型集合。用 using 限定寿命，取出的类型也只能在快照有效期间使用。
public sealed class TypeSnapshot : IReadOnlyList<Type>, IDisposable
{
    private MetadataLoadContext? _context;

    // 所有 Type 都来自 MetadataLoadContext（MLC），不是真实运行时程序集中的 Type
    private Type[]? _items;

    // 按程序集实例区分来源。用流加载的程序集没有 Location，延迟解析的依赖也要能查到。
    private readonly TypeScanner.AssemblyResolver _resolver;

    internal TypeSnapshot(MetadataLoadContext context, Type[] items, TypeScanner.AssemblyResolver resolver)
    {
        _context = context;
        _items = items;
        _resolver = resolver;
    }

    private Type[] Items => _items ?? throw new ObjectDisposedException(nameof(TypeSnapshot));

    public int Count => Items.Length;
    public Type this[int index] => Items[index];

    // 返回类型所属程序集的原始绝对路径，不要求文件现在仍存在。
    public string SourceFile(Type type)
    {
        ObjectDisposedException.ThrowIf(_context is null, this);
        ArgumentNullException.ThrowIfNull(type);
        return _resolver.Sources.TryGetValue(type.Assembly, out var file)
            ? file
            : throw new ArgumentException("Type does not belong to this snapshot.", nameof(type));
    }

    // 匹配注解和判断继承关系时，比较的两端都要来自同一份快照的元数据上下文。
    public Type Resolve<T>()
    {
        return Resolve(typeof(T));
    }

    public Type Resolve(Type type)
    {
        var context = _context ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        return context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, true)!;
    }

    // 结果是独立数组，修改数组不影响快照。
    public Type[] FindAll(Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return [.. this.Where(predicate)];
    }

    public IEnumerator<Type> GetEnumerator()
    {
        return new Enumerator(this);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public void Dispose()
    {
        _items = null;
        var context = _context;
        _context = null;
        context?.Dispose();
        _resolver.Dispose();
    }

    // 枚举器只保存位置，不在 Current 里另外保留一个已释放上下文的类型。
    private sealed class Enumerator(TypeSnapshot snapshot) : IEnumerator<Type>
    {
        private int _index = -1;

        public Type Current => (uint)_index < (uint)snapshot.Count
            ? snapshot[_index]
            : throw new InvalidOperationException("Enumerator is not positioned on a type.");

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            var count = snapshot.Count;
            if (_index < count) _index++;
            return _index < count;
        }

        public void Reset()
        {
            _index = -1;
        }

        public void Dispose()
        {
        }
    }
}
