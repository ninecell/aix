using System.Reflection;
using Tomlyn;
using Tomlyn.Model;

namespace Aix.Conf;

/// <summary>
///     进程内共享的一棵配置树，装着这个进程的全部配置。
///     用 <see cref="Load(string, ConfigVariables?, bool)" /> 把 TOML 文件读进来，之后随意组合：
///     按路径读一个值（<see cref="Get" />）、按路径写一个值（<see cref="Set(string, object)" />），
///     或者整个类地读出一个配置段（<see cref="Bind{T}" />）、把一个对象整个写进配置段（<see cref="Set{T}(T)" />）。
///     装载时传 main: true 的那棵会成为进程主配置，之后从 <see cref="Main" /> 全进程随处可读；
///     manifest 这类临时文件普通装载、用局部变量装着，不进 Main。
///     线程安全：读完全不加锁；写用写时复制（克隆写路径后原子换根），读写随时可以并发。
///     为低频更新设计——每次写都会克隆根段，高频写的数据请另选载体。
///     Get 段拿到的嵌套表是写前快照，只能读，不要修改它。
/// </summary>
public sealed class Config
{
    private readonly Lock _writeLock = new();

    // 已发布的树永不原地修改：写走写时复制，读端无锁直读
    private Dictionary<string, object> _root = new(StringComparer.OrdinalIgnoreCase);

    // 进程主配置：Load(main: true) 登记的那棵，全进程只此一份，重复登记报错
    private static Config? _main;

    /// <summary>进程主配置树：boot 时 Load(..., main: true) 装载的那棵，全进程随处可读；还没装载就访问会抛错。</summary>
    public static Config Main => _main ?? throw new InvalidOperationException("main config not loaded yet");

    /// <summary>创建空配置树，内容完全由程序写入。</summary>
    public Config()
    {
    }

    private Config(Dictionary<string, object> root)
    {
        _root = root;
    }

    /// <summary>装载 TOML 配置文件：解析 → 字符串值 ${VAR} 插值 → 构建配置树。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="variables">插值变量链；为 null 时不展开。</param>
    /// <param name="main">true 时把装载结果登记为进程主配置（<see cref="Main" />）；重复登记抛错。</param>
    /// <returns>装载后的配置树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(string path, ConfigVariables? variables = null, bool main = false)
    {
        using var stream = File.OpenRead(path);
        return Load(stream, variables, main);
    }

    /// <summary>从流装载 TOML 配置。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="variables">插值变量链；为 null 时不展开。</param>
    /// <param name="main">true 时把装载结果登记为进程主配置（<see cref="Main" />）；重复登记抛错。</param>
    /// <returns>装载后的配置树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(Stream stream, ConfigVariables? variables = null, bool main = false)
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
            throw new ConfigException("TOML root is not a table (configuration must be organized in [sections])");

        var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        CopyTable(table, root, "", variables ?? ConfigVariables.Empty);
        var config = new Config(root);
        if (!main) return config;

        if (_main is not null) throw new ConfigException("main config is already loaded");
        _main = config;

        return config;
    }

    /// <summary>
    /// 按路径读取：叶键返回值，段键返回该段嵌套表的写前快照（只能读）；
    /// 路径不存在返回 null。
    /// 如: Config.Get("server.name")
    /// </summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <returns>路径上的值；路径不存在为 null。</returns>
    public object? Get(string path)
    {
        return TryGet(path, out var value) ? value : null;
    }

    /// <summary>按路径尝试读取。</summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <param name="value">命中的值；路径不存在为 null。</param>
    /// <returns>路径是否存在。</returns>
    public bool TryGet(string path, out object? value)
    {
        ArgumentNullException.ThrowIfNull(path);
        value = null;
        var segments = path.Split('.');
        var current = Volatile.Read(ref _root);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (current.GetValueOrDefault(segments[i]) is not Dictionary<string, object> nested) return false;
            current = nested;
        }

        return current.TryGetValue(segments[^1], out value);
    }

    /// <summary>
    ///     按路径写入一个配置项：路径上缺的段自动创建。
    ///     value 是标量或数组时直接替换原值；是对象或字典时会被拆开、合并进目标段，只覆盖写出来的键。
    ///     写完之后，之前 Get 段拿到的旧表引用仍保持写前的样子。
    /// </summary>
    /// <param name="path">dot 分隔的全限定路径。</param>
    /// <param name="value">写入的值，不可为 null。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        var segments = path.Split('.');
        var decomposed = ConfigBinder.Decompose(value, path);

        // 写时复制：克隆根与写路径上的段，改完原子换根；并发写由锁串行化，保证不丢写
        lock (_writeLock)
        {
            var newRoot = new Dictionary<string, object>(_root, StringComparer.OrdinalIgnoreCase);
            var current = newRoot;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var next = current.GetValueOrDefault(segments[i]) is Dictionary<string, object> source
                    ? new Dictionary<string, object>(source, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); // 中间段缺失或原为标量时盖成空段（后写胜出）
                current[segments[i]] = next;
                current = next;
            }

            var leaf = segments[^1];
            current[leaf] = decomposed is Dictionary<string, object> subtree
                            && current.GetValueOrDefault(leaf) is Dictionary<string, object> target
                ? ConfigBinder.Merge(target, subtree)
                : decomposed;

            Volatile.Write(ref _root, newRoot);
        }
    }

    /// <summary>
    /// 把一个对象整个写进它对应的配置段：对象会被逐属性拆开写进去；段名由 <see cref="ConfigSectionAttribute" /> 或类型名约定决定。
    /// </summary>
    /// <typeparam name="T">要写入的类型。</typeparam>
    /// <param name="value">要写入的对象。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set<T>(T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        Set(SectionName(typeof(T)), value);
    }

    /// <summary>
    ///     从配置树反序列化出一个配置对象：新建 T 的实例，把它对应配置段里的键值逐个填到属性上。
    ///     段里没写的键保持属性默认值；整个段不存在，就返回一个全默认值的实例。
    ///     段里出现类型上没有的键（多半是配置写错了）会抛错；唯一的例外是命名子项——
    ///     类型里恰好有一个字符串键字典属性时，匹配不上的键都收进那个字典。
    /// </summary>
    /// <typeparam name="T">要绑定的类型，需要无参构造。</typeparam>
    /// <returns>绑定完成的实例。</returns>
    /// <exception cref="ConfigException">段内存在未知键、类型不匹配或无法构造实例。</exception>
    public T Bind<T>() where T : class, new()
    {
        return (T)Bind(typeof(T));
    }

    /// <summary>非泛型版：把 type 对应配置段的值绑定到 type 的新实例上并返回。</summary>
    /// <param name="type">要绑定的类型，需要无参构造。</param>
    /// <returns>绑定完成的实例。</returns>
    /// <exception cref="ConfigException">段内存在未知键、类型不匹配或无法构造实例。</exception>
    // ReSharper disable once MemberCanBePrivate.Global
    public object Bind(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var instance = Activator.CreateInstance(type);
        if (instance is null)
            throw new ConfigException(
                $"Cannot create an instance of {type.Name} (no parameterless constructor)");
        var section = SectionName(type);
        if (Volatile.Read(ref _root).GetValueOrDefault(section) is Dictionary<string, object> values)
            ConfigBinder.Bind(values, instance, section);
        return instance;
    }

    /// <summary>
    ///     推导类型的配置段名：标注了 <see cref="ConfigSectionAttribute" /> 用注解给的；
    ///     否则类名末尾的 Options 字样去掉后转小写，不以 Options 结尾就整个类名转小写。
    /// </summary>
    private static string SectionName(Type type)
    {
        var attr = type.GetCustomAttribute<ConfigSectionAttribute>();
        if (attr is not null) return attr.Name;
        var name = type.Name;
        return name.EndsWith("Options", StringComparison.Ordinal)
            ? name[..^"Options".Length].ToLowerInvariant()
            : name.ToLowerInvariant();
    }

    private static void CopyTable(TomlTable source, Dictionary<string, object> target, string prefix,
        ConfigVariables vars)
    {
        foreach (var (key, value) in source)
        {
            var path = prefix.Length == 0 ? key : $"{prefix}.{key}";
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
                    throw new ConfigException($"Config value \"{path}\" is null (TOML does not allow null values)",
                        path);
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
        for (var i = 0; i < array.Count; i++)
        {
            var item = array[i];
            if (item is string text)
                items[i] = ConfigExpander.Expand(text, vars);
            else if (item is null)
                throw new ConfigException($"Null value inside a TOML array at \"{path}\"", path);
            else
                items[i] = item;
        }

        return items;
    }
}
