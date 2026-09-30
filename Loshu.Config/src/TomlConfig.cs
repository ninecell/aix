using Tomlyn;
using Tomlyn.Model;

namespace Loshu.Config;

/// <summary>
/// 装载 TOML 节点配置（node.toml，对位 XIS 的节点配置文件）为 <see cref="ConfigOverlay"/>：
/// 解析 → 对字符串值做 ${VAR} 插值 → 展平为 dot 路径。文件中永远只有占位符，密钥不落盘。
/// 未知路径、类型不匹配在 <see cref="IConfigStore.ApplyOverlay"/> 时统一拒启。
/// </summary>
public static class TomlConfig
{
    /// <summary>从文件装载。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="variables">插值变量链；为 null 时不展开（等价 <see cref="ConfigVariables.Empty"/>）。</param>
    /// <returns>展平后的覆盖层。</returns>
    public static ConfigOverlay Load(string path, ConfigVariables? variables = null)
    {
        using var stream = File.OpenRead(path);
        return Load(stream, variables);
    }

    /// <summary>从流装载。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="variables">插值变量链；为 null 时不展开。</param>
    /// <returns>展平后的覆盖层。</returns>
    public static ConfigOverlay Load(Stream stream, ConfigVariables? variables = null)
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

        ConfigVariables vars = variables ?? ConfigVariables.Empty;
        var paths = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        Walk(table, "", vars, paths);
        return new ConfigOverlay(paths);
    }

    private static void Walk(TomlTable table, string prefix, ConfigVariables vars, Dictionary<string, object> paths)
    {
        foreach (var (key, value) in table)
        {
            string path = prefix.Length == 0 ? key : $"{prefix}.{key}";
            switch (value)
            {
                case TomlTable nested:
                    Walk(nested, path, vars, paths);
                    break;
                case string text:
                    paths[path] = ConfigExpander.Expand(text, vars);
                    break;
                case TomlArray array:
                    paths[path] = ExpandArray(array, vars);
                    break;
                case null:
                    throw new ConfigException($"Config value \"{path}\" is null (TOML does not allow null values)", path);
                default:
                    // 整数(long)/浮点(double)/布尔/日期、以及 [[表数组]] 原样透传，类型检查留到绑定期
                    paths[path] = value;
                    break;
            }
        }
    }

    private static object[] ExpandArray(TomlArray array, ConfigVariables vars)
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
                throw new ConfigException("Null value inside a TOML array");
            }
            else
            {
                items[i] = item;
            }
        }
        return items;
    }
}
