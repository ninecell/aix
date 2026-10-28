using System.Globalization;

namespace Aix.Config;

/// <summary>
///     本注解用来提供 TOML 配置单元与 C# 结构体/类的自动映射：标注在类型上，指定它对应哪个配置段，
///     序列化（<see cref="Config.Set{T}(T)" />）与反序列化（<see cref="Config.Bind{T}" />）时按这个段名转换。
///     不标注时，段名从类名推导：类名末尾的 <c>Options</c> 字样去掉，剩下的部分转小写就是段名；
///     类名不是以 <c>Options</c> 结尾的，就整个类名转小写。段名匹配不分大小写。
///     <code>
/// [ConfigSection("storage")]
/// public sealed class StorageOptions
/// {
///     public string Addr { get; init; } = "0.0.0.0:0";
///     public string[] Tags { get; init; } = [];
///     public RetryOptions Retry { get; init; } = new();              // 子表结构固定 → 嵌套 options 类型
///     public Dictionary&lt;string, string&gt; Nodes { get; init; } = [];      // 命名子项、键不定 → 字符串键字典
/// }
///
/// public sealed class RetryOptions
/// {
///     public int Interval { get; init; } = 10;
/// }
/// </code>
///     对应的 TOML 段：
///     <code>
/// [storage]
/// addr = "10.0.0.1:9000"
/// tags = ["ssd", "backup"]
/// nodes = { master = "10.0.0.2:9000", replica = "10.0.0.3:9000" }
///
/// [storage.retry]
/// interval = 30
/// </code>
///     内联表与 [段.子表] 是同一数据形态：键固定为已知字段时声明嵌套 options 类型，键是命名子项时声明字符串键字典。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class ConfigSectionAttribute(string name) : Attribute
{
    /// <summary>配置段名，匹配时大小写不敏感。</summary>
    public string Name { get; } = name;
}

public abstract record ConfigSectionBase
{
    // 自定义参数字典
    // 未知键收进自定义参数字典中
    // ReSharper disable once MemberCanBePrivate.Global
    // ReSharper disable once CollectionNeverUpdated.Global
    public Dictionary<string, object> Extra { get; init; } = new();

    public T? Get<T>(string key, T? def = default)
    {
        if (!Extra.TryGetValue(key, out var raw)) return def;
        if (raw is T hit) return hit;
        return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
    }
}
