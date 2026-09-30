using System.Reflection;
using Tomlyn;
using Tomlyn.Model;

namespace Loshu.Config;

/// <summary>
/// 进程内配置树：段 → 键 → 值，值可为标量、数组或嵌套段。
/// 内容来源不设先后：TOML 文件装载（<see cref="Load(string, ConfigVariables?)"/>）、
/// 按路径写入（<see cref="Set(string, object)"/>）、按类型整体写入（<see cref="Set{T}(T)"/>）；
/// 读取支持按路径取值（<see cref="Get"/>）与按类型绑定（<see cref="Bind{T}"/>）。
/// 写入不加锁：全部写入须在并发读取开始前单线程完成。
/// </summary>
public sealed class Config
{
    private readonly Dictionary<string, object> _root;

    /// <summary>创建空配置树，内容完全由程序写入。</summary>
    public Config()
    {
        _root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }

    private Config(Dictionary<string, object> root)
    {
        _root = root;
    }

    /// <summary>装载 TOML 配置文件：解析 → 字符串值 ${VAR} 插值 → 构建配置树。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="variables">插值变量链；为 null 时不展开。</param>
    /// <returns>装载后的配置树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(string path, ConfigVariables? variables = null)
    {
        using var stream = File.OpenRead(path);
        return Load(stream, variables);
    }

    /// <summary>从流装载 TOML 配置。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="variables">插值变量链；为 null 时不展开。</param>
    /// <returns>装载后的配置树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(Stream stream, ConfigVariables? variables = null)
    {
        TomlTable? table;
        try
        {
            table = TomlSerializer.Deserialize<TomlTable>(stream);
        }
        catch (TomlException e)
        {
            throw new ConfigException($"Failed to parse TOML: {e.Message}", innerException: e);
        }
        if (table is null)
        {
            throw new ConfigException("TOML root is not a table (configuration must be organized in [sections])");
        }

        var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        CopyTable(table, root, "", variables ?? ConfigVariables.Empty);
        return new Config(root);
    }

    /// <summary>按路径读取：叶键返回值，段键返回该段嵌套表的共享引用；路径不存在返回 null。</summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <returns>路径上的值；路径不存在为 null。</returns>
    public object? Get(string path) => TryGet(path, out object? value) ? value : null;

    /// <summary>按路径尝试读取。</summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <param name="value">命中的值；路径不存在为 null。</param>
    /// <returns>路径是否存在。</returns>
    public bool TryGet(string path, out object? value)
    {
        ArgumentNullException.ThrowIfNull(path);
        value = null;
        string[] segments = path.Split('.');
        Dictionary<string, object> current = _root;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (current.GetValueOrDefault(segments[i]) is not Dictionary<string, object> nested)
            {
                return false;
            }
            current = nested;
        }
        return current.TryGetValue(segments[^1], out value);
    }

    /// <summary>
    /// 按路径写入：中间段不存在时自动创建；值为段（字典或普通对象）时分解后合并进目标段
    /// （只覆盖写出的键），标量与数组直接替换。
    /// </summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <param name="value">写入的值，不可为 null。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        string[] segments = path.Split('.');
        Dictionary<string, object> current = _root;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (current.GetValueOrDefault(segments[i]) is not Dictionary<string, object> nested)
            {
                // 中间段原为标量时覆盖为空段（后写胜出）
                nested = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                current[segments[i]] = nested;
            }
            current = nested;
        }

        object decomposed = ConfigBinder.Decompose(value, path);
        if (decomposed is Dictionary<string, object> subtree)
        {
            if (current.GetValueOrDefault(segments[^1]) is Dictionary<string, object> target)
            {
                ConfigBinder.Merge(target, subtree);
                return;
            }
            current[segments[^1]] = subtree;
            return;
        }
        current[segments[^1]] = decomposed;
    }

    /// <summary>按类型整体写入：对象全部分解后写入该类型对应的配置段；段名规则见 <see cref="ConfigSectionAttribute"/>。</summary>
    /// <typeparam name="T">options 类型。</typeparam>
    /// <param name="options">要写入的对象。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set<T>(T options) where T : class
    {
        ArgumentNullException.ThrowIfNull(options);
        Set(SectionName(typeof(T)), options);
    }

    /// <summary>
    /// 按类型绑定：创建实例，把该类型对应配置段中存在的键绑定到属性；键不存在时属性保持默认值，
    /// 段整体不存在时返回全默认值实例。段内未被任何属性匹配的键，在类型恰有一个字符串键字典属性时
    /// 流入该属性（命名子项），否则视为未知键抛错；值无法转换时抛错。
    /// </summary>
    /// <typeparam name="T">options 类型，须有无参构造。</typeparam>
    /// <returns>绑定完成的实例。</returns>
    /// <exception cref="ConfigException">段内存在未知键、类型不匹配或无法构造实例。</exception>
    public T Bind<T>() where T : class, new() => (T)Bind(typeof(T));

    /// <summary>按类型绑定（非泛型版）。</summary>
    /// <param name="optionsType">options 类型，须为含无参构造的引用类型。</param>
    /// <returns>绑定完成的实例。</returns>
    /// <exception cref="ConfigException">段内存在未知键、类型不匹配或无法构造实例。</exception>
    public object Bind(Type optionsType)
    {
        ArgumentNullException.ThrowIfNull(optionsType);
        object? instance = Activator.CreateInstance(optionsType);
        if (instance is null)
        {
            throw new ConfigException($"Cannot create an instance of {optionsType.Name} (no parameterless constructor)");
        }
        string section = SectionName(optionsType);
        if (_root.GetValueOrDefault(section) is Dictionary<string, object> values)
        {
            ConfigBinder.Bind(values, instance, section);
        }
        return instance;
    }

    /// <summary>推导类型的配置段名：优先 <see cref="ConfigSectionAttribute"/>，否则类型名去掉 Options 后缀后小写。</summary>
    private static string SectionName(Type optionsType)
    {
        var attr = optionsType.GetCustomAttribute<ConfigSectionAttribute>();
        if (attr is not null)
        {
            return attr.Name;
        }
        string name = optionsType.Name;
        return name.EndsWith("Options", StringComparison.Ordinal)
            ? name[..^"Options".Length].ToLowerInvariant()
            : name.ToLowerInvariant();
    }

    private static void CopyTable(TomlTable source, Dictionary<string, object> target, string prefix, ConfigVariables vars)
    {
        foreach (var (key, value) in source)
        {
            string path = prefix.Length == 0 ? key : $"{prefix}.{key}";
            switch (value)
            {
                case TomlTable nested:
                    var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    target[key] = child;
                    CopyTable(nested, child, path, vars);
                    break;
                case string text:
                    target[key] = ConfigExpander.Expand(text, vars);
                    break;
                case TomlArray array:
                    target[key] = ExpandArray(array, vars, path);
                    break;
                case null:
                    throw new ConfigException($"Config value \"{path}\" is null (TOML does not allow null values)", path);
                default:
                    // 整数(long)/浮点(double)/布尔/日期与 [[表数组]] 原样透传，类型检查留到绑定期
                    target[key] = value;
                    break;
            }
        }
    }

    private static object[] ExpandArray(TomlArray array, ConfigVariables vars, string path)
    {
        var items = new object[array.Count];
        for (int i = 0; i < array.Count; i++)
        {
            object? item = array[i];
            if (item is string text)
            {
                items[i] = ConfigExpander.Expand(text, vars);
            }
            else if (item is null)
            {
                throw new ConfigException($"Null value inside a TOML array at \"{path}\"", path);
            }
            else
            {
                items[i] = item;
            }
        }
        return items;
    }
}
