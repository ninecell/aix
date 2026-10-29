using System.Diagnostics.CodeAnalysis;
using Tomlyn;
using Tomlyn.Model;

namespace Aix.Conf;

/// <summary>
///     一棵配置树，装着一批 TOML 配置。
///     读用 <see cref="Get{T}(string)" />：路径指到段（如 "datasource.main"）就把整段拼成一个对象，
///     指到单个键（如 "node.admin"）就转成数字、字符串这些；段或键不存在会报错，
///     可能不存在的用 <see cref="TryGet{T}(string, out T)" />。
///     写用 <see cref="Set(string, object)" />：按路径改一个值，程序运行中改配置（如调日志级别）走这里。
///     装载分两种：只给文件名的 <see cref="Load(string, LoadOptions?)" /> 读一棵临时树，谁调用谁拿着，
///     用完就扔（manifest 这类）；带空间名的 <see cref="Load(string, string, LoadOptions?)" /> 把文件
///     装进一个空间，进程里随处用 <see cref="Space" /> 取到同一棵树，boot 装的节点配置走这里。
///     同一个空间装多个文件会合并（只盖后装文件里写出来的键）；同一个文件装两遍会报错。
///     线程安全：读完全不加锁；写不改旧树，先复制一份改完再整个换掉，读写可以同时进行。
///     为低频更新设计——每次写都要复制整条路径，高频写的数据请换别的载体。
/// </summary>
public sealed class Config
{
    private readonly Lock _writeLock = new();

    // 当前这棵树。发布之后永不原地修改：写的时候复制一份、改完整个换掉，读的一边不用加锁
    private Dictionary<string, object> _root = new(StringComparer.OrdinalIgnoreCase);

    // 这棵树由哪些文件装出来（完整路径），用来挡"同一个文件往一个空间装两遍"
    private readonly List<string> _files = [];

    // 空间登记表：空间名 → 树。带空间名装载的配置都在这里，进程内随处可取
    private static readonly Lock _registryLock = new();
    private static readonly Dictionary<string, Config> _spaces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>创建空配置树，内容完全由程序写入。</summary>
    public Config()
    {
    }

    private Config(Dictionary<string, object> root)
    {
        _root = root;
    }

    // ---- 装载 ----

    /// <summary>装载一个 TOML 文件当临时配置树：不登记空间，谁调用谁拿着用。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var stream = File.OpenRead(path);
        return Load(stream, options);
    }

    /// <summary>从流装载一棵临时配置树。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时树。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Config Load(Stream stream, LoadOptions? options = null)
    {
        return new Config(Parse(stream, options));
    }

    /// <summary>
    ///     把 TOML 文件装进一个空间：空间还不存在就建一棵新树并登记；已存在就把文件内容合并进那棵树
    ///     （两边都有的段，只盖文件里写出来的键，后装的盖先装的）。同一个文件往同一个空间装第二遍会报错。
    ///     返回值就是这个空间的那棵树，进程里其他地方用 <see cref="Space" /> 取到的是同一棵。
    /// </summary>
    /// <param name="space">空间名，自己定（如 "main"）；同名即同一棵树，不分大小写。</param>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>该空间的配置树。</returns>
    /// <exception cref="ConfigException">语法错误、存在未定义变量，或同一文件重复装载。</exception>
    public static Config Load(string space, string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(path);

        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        var root = Parse(stream, options);

        lock (_registryLock)
        {
            if (_spaces.TryGetValue(space, out var existing))
            {
                existing.LoadMore(full, root);
                return existing;
            }

            var created = new Config(root);
            created._files.Add(full);
            _spaces[space] = created;
            return created;
        }
    }

    /// <summary>取一个空间里的树；这个空间还没装载过任何文件会报错。</summary>
    /// <param name="space">空间名，不分大小写。</param>
    public static Config Space(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (_registryLock)
        {
            return _spaces.TryGetValue(name, out var config)
                ? config
                : throw new ConfigException($"Config space \"{name}\" is not loaded yet");
        }
    }

    // 把新解析的内容合并进这棵树（空间装第二、第三个文件时走这里）
    private void LoadMore(string full, Dictionary<string, object> incoming)
    {
        lock (_writeLock)
        {
            if (_files.Contains(full))
                throw new ConfigException($"Config file is already loaded in this space: {full}");
            Volatile.Write(ref _root, ConfigBinder.Merge(_root, incoming));
            _files.Add(full);
        }
    }

    // ---- 读 ----

    /// <summary>
    ///     按路径读一个配置并转成 T。路径指到段时 T 是一个类，把整段拼成对象
    ///     （段里没写的键保持属性默认值，段里出现类上没有的键会报错，除非类继承
    ///     <see cref="ConfigSectionBase" />）；指到单个键时 T 是数字、字符串这些，直接转换。
    ///     如：Get&lt;NodeOptions&gt;("node")、Get&lt;int&gt;("node.admin")。
    /// </summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">dot 分隔的路径。</param>
    /// <exception cref="ConfigException">路径不存在、段内未知键或类型转换失败。</exception>
    public T Get<T>(string path)
    {
        if (!TryGetRaw(path, out var value))
            throw new ConfigException($"Config path \"{path}\" does not exist", path);
        return (T)ConfigBinder.ConvertValue(value, typeof(T), path);
    }

    /// <summary>按路径尝试读取并转成 T：路径不存在返回 false（类型转换失败仍然抛错）。</summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">dot 分隔的路径。</param>
    /// <param name="value">读到的值；路径不存在为 default。</param>
    public bool TryGet<T>(string path, out T value)
    {
        if (!TryGetRaw(path, out var raw))
        {
            value = default!;
            return false;
        }

        value = (T)ConfigBinder.ConvertValue(raw, typeof(T), path);
        return true;
    }

    /// <summary>列出 path 段下面的子段名（值是表的键才算段）；path 省略时列顶层段名。</summary>
    /// <param name="path">dot 分隔的路径，空串表示顶层。</param>
    /// <exception cref="ConfigException">路径不存在。</exception>
    public string[] Sections(string path = "")
    {
        ArgumentNullException.ThrowIfNull(path);
        var current = Volatile.Read(ref _root);
        if (path.Length > 0)
        {
            foreach (var segment in path.Split('.'))
            {
                if (current.GetValueOrDefault(segment) is not Dictionary<string, object> nested)
                    throw new ConfigException($"Config path \"{path}\" does not exist", path);
                current = nested;
            }
        }

        var names = new List<string>();
        foreach (var (key, value) in current)
            if (value is Dictionary<string, object>)
                names.Add(key);
        return [.. names];
    }

    // 沿路径走到目标键，拿到树里的原始值；读的是发布中的树，不加锁。树里不存 null 值，命中即非空
    private bool TryGetRaw(string path, [NotNullWhen(true)] out object? value)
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

    // ---- 写 ----

    /// <summary>
    ///     按路径写入一个配置项：路径上缺的段自动创建。
    ///     value 是数字、字符串或数组时直接替换原值；是对象或字典时会被拆开、合并进目标段，只覆盖写出来的键。
    /// </summary>
    /// <param name="path">dot 分隔的路径。</param>
    /// <param name="value">写入的值，不可为 null。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        var segments = path.Split('.');
        var decomposed = ConfigBinder.Decompose(value, path);

        // 写之前先复制：克隆根与写路径上的段，改完整个换掉；并发写由锁排好队，保证不丢写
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

    // ---- 解析 ----

    // 把 TOML 流变成配置树：解析、把字符串里的 ${VAR} 换成变量值、逐层装进字典
    private static Dictionary<string, object> Parse(Stream stream, LoadOptions? options)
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
        CopyTable(table, root, "", options?.Variables ?? ConfigVariables.Empty);
        return root;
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
                    // 整数(long)/浮点(double)/布尔/日期与 [[表数组]] 按原样放进树里，类型检查留到读取时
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
