using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Aix.Conf;

/// <summary>
///     让配置类型声明自己的段名，并接收未映射到属性的自定义参数。
///     说明：读取时，未匹配的键会保存在 <see cref="Extra" /> 中。普通对象遇到未知键则会报错。
///     如果整个子段的键都不固定，可以直接用字典属性接收。
/// </summary>
public abstract record Section
{
    ///     <summary>省略读取路径时使用的段名，例如 [node] 对应 node。子类须提供非空名称。</summary>
    public abstract string SectionName { get; }

    /// <summary>保存段内未匹配到属性的键及其未经转换的值。</summary>
    public Dictionary<string, object> Extra { get; init; } = new();

    /// <summary>
    ///     读取自定义参数并转换成 T，找不到键时返回 def。
    ///     注意：默认按大小写精确匹配键名。转换失败会抛出异常，不会返回 def。
    /// </summary>
    public T? Get<T>(string key, T? def = default)
    {
        if (!Extra.TryGetValue(key, out var raw)) return def;
        if (raw is T hit) return hit;
        return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     检查本段标为 <see cref="ItemAttribute.Required" /> 的属性，把所有缺失项写入 messages，没有缺失项时返回 true。
    ///     注意：读取配置不会自动校验。校验依据是当前属性值，null、空字符串和纯空白字符串视为缺失，0 和 false 都算有值。
    ///     说明：重写此方法时可先调用 base.Validate(out messages)，再追加取值范围等检查结果，最后返回 messages.Count == 0。
    /// </summary>
    public virtual bool Validate(out List<string> messages)
    {
        messages = [];
        foreach (var (key, value, item) in Entries(this))
        {
            if (item is not { Required: true }) continue;
            var missing = value switch
            {
                string text => string.IsNullOrWhiteSpace(text),
                null => true,
                _ => false
            };
            if (missing) messages.Add($"'{SectionName}.{key}' is required");
        }

        return messages.Count == 0;
    }

    /// <summary>
    ///     生成本段的 TOML 配置样本，按 <see cref="ItemAttribute" /> 添加说明和必填标记。
    ///     说明：优先使用新实例的默认值。若没有公共无参构造函数或构造时抛出异常，则改用当前实例的值。
    ///     注意：样本不包含 Extra、值为 null 的属性或无法写成行内数组的列表。
    /// </summary>
    public virtual string Sample()
    {
        return Templates.Build(this);
    }

    // 列出配置项的键、值和标注，供必填校验与样本生成共用。
    // 说明：按属性的元数据顺序输出，让样本和校验消息的顺序保持一致。
    internal static IEnumerable<(string Key, object? Value, ItemAttribute? Item)> Entries(object container)
    {
        if (container is IDictionary dict)
        {
            // 通过 IDictionary 的枚举器直接取键和值，避免把泛型字典的 KeyValuePair 当作 DictionaryEntry。
            // 字典不保证枚举顺序，按键排序才能得到稳定的样本。
            var entries = new List<(string key, object? value)>();
            var it = dict.GetEnumerator();
            while (it.MoveNext()) entries.Add(((string)it.Key, it.Value));
            foreach (var (key, value) in entries.OrderBy(e => e.key, StringComparer.Ordinal))
                yield return (key, value, null);
            yield break;
        }

        foreach (var prop in container.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.MetadataToken))
        {
            // 段名和读取时收集的自定义参数都不是声明的配置项。
            if (container is Section && prop.Name is nameof(SectionName) or nameof(Extra)) continue;
            yield return (ConfigKey(prop.Name), prop.GetValue(container), prop.GetCustomAttribute<ItemAttribute>());
        }
    }

    // 把属性名的首字母改成小写，作为样本和校验消息中的配置键。
    private static string ConfigKey(string name)
    {
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
