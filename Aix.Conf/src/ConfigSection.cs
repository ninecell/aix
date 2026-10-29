using System.Globalization;

namespace Aix.Conf;

/// <summary>
///     配置段类型的基类。继承它等于声明：这个段允许带自定义参数——读取时段里没对上属性的键
///     不当作错误，收进 <see cref="Extra" />。不继承的类型，段里出现对不上的键会直接报错
///     （多半是配置写错了，越早报越好）。
/// </summary>
public abstract record ConfigSectionBase
{
    /// <summary>自定义参数：段里没对上属性名的键都收在这里，值保持配置树里的原样。</summary>
    public Dictionary<string, object> Extra { get; init; } = new();

    /// <summary>取一个自定义参数并转换成 T；key 不存在时返回 def。</summary>
    public T? Get<T>(string key, T? def = default)
    {
        if (!Extra.TryGetValue(key, out var raw)) return def;
        if (raw is T hit) return hit;
        return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
    }
}
