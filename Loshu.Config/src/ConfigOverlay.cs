namespace Loshu.Config;

/// <summary>
/// 路径级配置覆盖层：dot 路径 → 已展开的值，如 <c>gateway.addr = "0.0.0.0:10010"</c>。
/// 通常由配置文件装载（见 <see cref="TomlConfig"/>），经 <see cref="IConfigStore.ApplyOverlay"/>
/// 织入 options 实例；只覆盖显式写出的项。
/// </summary>
public sealed class ConfigOverlay
{
    /// <summary>空覆盖层。</summary>
    public static ConfigOverlay Empty { get; } = new([]);

    /// <summary>路径 → 值。路径大小写不敏感（保留原始书写形式）；值不可为 null。</summary>
    public IReadOnlyDictionary<string, object> Values { get; }

    /// <summary>用已展开的路径值构建覆盖层；同路径重复时后者覆盖前者。</summary>
    /// <param name="values">路径值集合。</param>
    public ConfigOverlay(IEnumerable<KeyValuePair<string, object>> values)
    {
        var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, value) in values)
        {
            ArgumentNullException.ThrowIfNull(value, nameof(value));
            dict[path] = value;
        }
        Values = dict;
    }
}
