using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Aix.Conf;

/// <summary>
///     配置段类型的基类。
///     继承它等于声明：这个段允许带自定义参数——读取时段里没对上属性的键不当作错误，收进 <see cref="Extra" />。
///     不继承的类型，段里出现对不上的键会直接报错（多半是配置写错了，越早报越好）；
///     想按任意键收的段，把目标属性写成字典类型就行。
/// </summary>
public abstract record Section
{
    /// <summary>这个配置段对应的段名（TOML 里 [xxx] 的 xxx），每个子类必须声明。</summary>
    public abstract string SectionName { get; }

    /// <summary>自定义参数：段里没对上属性的键都收在这里，值保持配置树里的原样。</summary>
    public Dictionary<string, object> Extra { get; init; } = new();

    /// <summary>取一个自定义参数并转换成 T；key 不存在时返回 def。</summary>
    public T? Get<T>(string key, T? def = default)
    {
        if (!Extra.TryGetValue(key, out var raw)) return def;
        if (raw is T hit) return hit;
        return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     校验本段配置是否合法：标了 <see cref="DescAttribute.Required" /> 的属性逐项检查
    ///     （字符串须非空白，其余引用类型须非 null；值类型没有"缺"的概念，不查），
    ///     有缺的一次性全报出来，不挤牙膏。
    ///     范围类检查（如 id 必须大于 0）在子类 override 里补：先调 base.Validate() 再查自己的。
    /// </summary>
    /// <exception cref="ConfigException">有必填项缺失；Path 为段名，消息列出全部缺失项。</exception>
    public virtual void Validate()
    {
        List<string>? missing = null;
        foreach (var (key, value, desc) in Entries(this))
        {
            if (desc is not { Required: true }) continue;
            var ok = value switch
            {
                string text => !string.IsNullOrWhiteSpace(text),
                null => false,
                _ => true
            };
            if (ok) continue;
            (missing ??= []).Add($"'{SectionName}.{key}' is required");
        }

        if (missing is not null)
            throw new ConfigException(string.Join("; ", missing), SectionName);
    }

    /// <summary>
    ///     生成本段配置的 toml 模板：段头一行、每个属性一行默认值，带 <see cref="DescAttribute" />
    ///     的项上面加注释行，必填项在注释里标出。默认值取属性声明时的初始值（造一个新实例来读），
    ///     模板反映的永远是代码里的缺省，不是某个实例被配置文件覆盖后的值。
    /// </summary>
    public virtual string Template()
    {
        return Templates.Build(this);
    }

    // 把一个容器拆成 (键, 值, 说明) 三元组：段类型和普通对象按属性，字典按键值对。
    // Validate 与 Template.Build 都吃它。声明序取属性：反射本身不保证顺序，按元数据 token 排，
    // 模板输出和校验报错的条目顺序都靠它稳定
    internal static IEnumerable<(string Key, object? Value, DescAttribute?)> Entries(object container)
    {
        if (container is IDictionary dict)
        {
            // 泛型字典虽实现 IDictionary，但非泛型枚举吐的是 KeyValuePair，只有
            // IDictionaryEnumerator 才保证 DictionaryEntry；字典枚举顺序没有契约，按键排序让模板稳定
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
            // 段名是类型声明的元数据，Extra 是读取期的口袋，都不进模板
            if (container is Section && prop.Name is nameof(SectionName) or nameof(Extra)) continue;
            // 配置键跟 toml 文件的写法（camelCase），不跟 C# 属性名
            yield return (ConfigKey(prop.Name), prop.GetValue(container), prop.GetCustomAttribute<DescAttribute>());
        }
    }

    private static string ConfigKey(string name)
    {
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
