using System.Collections;

namespace Aix.Alc;

public sealed partial class TypeInspector
{
    /// <summary>检查范围内的全部类型，首次访问时读取。其他程序集仅用于解析依赖。</summary>
    /// <remarks>列表和枚举器只在检查器释放前有效。</remarks>
    public IReadOnlyList<Type> Types
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_context is null, this);
                _items ??= CollectTypes();
                return field ??= new TypeList(this);
            }
        }
    }

    // 只通过检查器访问类型，保留列表和枚举器不会阻止释放后的类型数组回收。
    private sealed class TypeList(TypeInspector inspector) : IReadOnlyList<Type>
    {
        public int Count => inspector.Items.Length;
        public Type this[int index] => inspector.Items[index];

        public IEnumerator<Type> GetEnumerator()
        {
            ObjectDisposedException.ThrowIf(inspector._context is null, inspector);
            return new Enumerator(this);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // 枚举时只保存位置，不缓存当前 Type 或底层数组。
    private sealed class Enumerator(TypeList types) : IEnumerator<Type>
    {
        private int _index = -1;

        public Type Current => (uint)_index < (uint)types.Count
            ? types[_index]
            : throw new InvalidOperationException("Enumerator is not positioned on a type.");

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            var count = types.Count;
            if (_index < count) _index++;
            return _index < count;
        }

        public void Reset() => _index = -1;
        public void Dispose() { }
    }
}
