using MemoryPack;

namespace Aix.Core.Service;

// 运行时数据存储仓库
// 凡是需要热更时保留的数据,都应放在 store 中
// 否则热更时会丢失
// 注意: 所有服务的实例对象,都是 actor 内部可见的,无法跨服务直接引用其他服务实例的方法\属性
// 本类非线程安全,一般只会在 actor 内部调用

public class StateStore
{
    // 两态格子:运行期活对象 / 换版后待还原字节,互斥
    private readonly record struct Slot(object? Live, byte[]? Bytes);

    // 双层表:category → Bucket(主键串 → 格子);平格子 = 默认 category
    private readonly Dictionary<string, Bucket> _buckets = new();

    /// <summary>
    /// 拿某一层 category 的格子桶；这层还不存在时当场建一个空的。
    /// 桶是长期对象，但换版换袋后旧桶装的是旧数据，不要跨换版持有。
    /// </summary>
    public Bucket Of(string category)
    {
        if (_buckets.TryGetValue(category, out var bucket)) return bucket;
        bucket = new Bucket();
        _buckets.Add(category, bucket);
        return bucket;
    }

    /// <summary>一层 category 的格子桶，由 <see cref="Of"/> 拿到。</summary>
    public sealed class Bucket
    {
        // 主键串 → 格子
        private readonly Dictionary<string, Slot> _slots = new();

        /// <summary>放一个值进格子；key 已存在时覆盖旧值。value 不许为 null。</summary>
        public void Add(string key, object value)
        {
            ArgumentNullException.ThrowIfNull(value);
            _slots[key] = new Slot(value, null);
        }

        /// <summary>
        /// 取一个值；
        /// 类型取错抛 InvalidCastException。
        /// </summary>
        public T? Get<T>(string key)
        {
            if (!_slots.TryGetValue(key, out var slot)) return default;
            // 非热更时期: 直接取 live 的值
            if (slot.Live is not null) return (T)slot.Live;

            // 热更后首次: 从 byte 还原
            if (slot.Bytes is not { } bytes) return default;
            var v = MemoryPackSerializer.Deserialize<T>(bytes);
            _slots[key] = new Slot(v, null);
            return v;
        }

        /// <summary>删一个格子；key 不存在也不报错。</summary>
        public void Remove(string key)
        {
            _slots.Remove(key);
        }
    }
}
