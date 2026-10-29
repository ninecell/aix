using Tomlyn;
using Tomlyn.Model;

namespace Aix.Conf;

/// <summary>
///     配置门面：负责装载 TOML 文件和管理空间，自己不存配置。
///     两种装载：只给文件名的 <see cref="Load(string, LoadOptions?)" /> 造一个临时容器，谁调用谁拿着，
///     用完就扔（manifest 这类）；带空间名的 <see cref="Load(string, string, LoadOptions?)" /> 把文件
///     装进一个空间，进程里随处用 <see cref="Space(string)" /> 取到同一个容器，boot 装的节点配置走这里。
///     配置本身在 <see cref="Space" /> 容器上：读 Get、写 Set。
///     同一个空间装多个文件会合并（只盖后装文件里写出来的键）；同一个文件装两遍会报错。
/// </summary>
public static class Config
{
    // 临时空间名(不保存)
    private const string TransientSpace = "";

    // 空间登记表：空间名 → 容器。带空间名装载的配置都在这里，进程内随处可取
    private static readonly Lock RegistryLock = new();
    private static readonly Dictionary<string, Space> Container = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>装载一个 TOML 文件当临时配置容器：不登记空间，谁调用谁拿着用。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时容器。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Space Load(string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        return new Space(TransientSpace, Parse(stream, options), full);
    }

    /// <summary>从流装载一个临时配置容器（没有来源文件）。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时容器。</returns>
    /// <exception cref="ConfigException">语法错误或存在未定义变量。</exception>
    public static Space Load(Stream stream, LoadOptions? options = null)
    {
        return new Space(TransientSpace, Parse(stream, options));
    }

    /// <summary>
    ///     把 TOML 文件装进一个空间：空间还不存在就建一个容器并登记；已存在就把文件内容合并进那个容器
    ///     （两边都有的段，只盖文件里写出来的键，后装的盖先装的）。同一个文件往同一个空间装第二遍会报错。
    ///     返回值就是这个空间的容器，进程里其他地方用 <see cref="Space(string)" /> 取到的是同一个。
    /// </summary>
    /// <param name="space">空间名，自己定（如 "main"）；同名即同一个容器，不分大小写。</param>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>该空间的配置容器。</returns>
    /// <exception cref="ConfigException">语法错误、存在未定义变量，或同一文件重复装载。</exception>
    public static Space Load(string space, string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(path);

        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        var root = Parse(stream, options);

        lock (RegistryLock)
        {
            if (!Container.TryGetValue(space, out var existing))
            {
                existing = new Space(space);
                Container[space] = existing;
            }

            existing.LoadMore(full, root);
            return existing;
        }
    }

    /// <summary>取一个空间的容器；这个空间还没装载过任何文件会报错。</summary>
    /// <param name="name">空间名，不分大小写。</param>
    public static Space Space(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (RegistryLock)
        {
            return Container.TryGetValue(name, out var space)
                ? space
                : throw new ConfigException($"Config space \"{name}\" is not loaded yet");
        }
    }

    /// <summary>列出当前已装载的空间名。</summary>
    public static string[] Spaces()
    {
        lock (RegistryLock)
        {
            return [.. Container.Keys];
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
        CopyTable(table, root, "", options?.Variables ?? Variables.Empty);
        return root;
    }

    private static void CopyTable(TomlTable source, Dictionary<string, object> target, string prefix,
        Variables vars)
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
                    target[key] = Expander.Expand(text, vars);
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

    private static object[] ExpandArray(TomlArray array, Variables vars, string path)
    {
        var items = new object[array.Count];
        for (var i = 0; i < array.Count; i++)
        {
            var item = array[i];
            items[i] = item switch
            {
                string text => Expander.Expand(text, vars),
                null => throw new ConfigException($"Null value inside a TOML array at \"{path}\"", path),
                _ => item
            };
        }

        return items;
    }
}
