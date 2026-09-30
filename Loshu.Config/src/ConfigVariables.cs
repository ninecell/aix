using System.Collections;

namespace Loshu.Config;

/// <summary>
/// <c>${VAR}</c> 插值的变量来源：装载配置时，字符串里的 <c>${VAR}</c> 从这里取值。
/// 常见来源都备好了：环境变量（<see cref="FromEnvironment"/>）、
/// 命令行 <c>--var NAME=VALUE</c>（<see cref="FromArgs"/>）、现成字典（<see cref="FromDictionary"/>）；
/// 多个来源可以用 <see cref="Chain"/> 串成一条链，排前面的优先取，变量名不分大小写。
/// </summary>
public sealed class ConfigVariables
{
    private readonly Dictionary<string, string> _values;
    private readonly ConfigVariables? _next;

    private ConfigVariables(Dictionary<string, string> values, ConfigVariables? next)
    {
        _values = values;
        _next = next;
    }

    /// <summary>空变量源：任何变量都取不到。</summary>
    public static ConfigVariables Empty { get; } = new([], null);

    /// <summary>从当前进程环境变量构建。</summary>
    public static ConfigVariables FromEnvironment()
    {
        var env = Environment.GetEnvironmentVariables();
        var values = new Dictionary<string, string>(env.Count, StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in env)
        {
            values[(string)entry.Key] = (string?)entry.Value ?? "";
        }
        return new ConfigVariables(values, null);
    }

    /// <summary>
    /// 从命令行参数解析 <c>--var NAME=VALUE</c> 对，其余参数忽略。
    /// </summary>
    /// <param name="args">完整命令行参数列表。</param>
    public static ConfigVariables FromArgs(IReadOnlyList<string> args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] != "--var")
            {
                continue;
            }
            if (i + 1 >= args.Count)
            {
                throw new ConfigException("--var expects a following NAME=VALUE argument");
            }
            string pair = args[i + 1];
            int eq = pair.IndexOf('=');
            if (eq <= 0)
            {
                throw new ConfigException($"--var argument must be in NAME=VALUE form, got \"{pair}\"");
            }
            values[pair[..eq]] = pair[(eq + 1)..];
            i++;
        }
        return new ConfigVariables(values, null);
    }

    /// <summary>从程序内字典构建。</summary>
    public static ConfigVariables FromDictionary(IReadOnlyDictionary<string, string> values)
        => new(new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase), null);

    /// <summary>
    /// 按序组合多个源：查找时先声明者优先，全部未命中返回 false。null 项跳过；
    /// 源本身是链时展平接入（<c>Chain(Chain(a, b), c)</c> 等价于 <c>Chain(a, b, c)</c>）。
    /// </summary>
    /// <param name="sources">按优先级降序排列的变量源。</param>
    public static ConfigVariables Chain(params ReadOnlySpan<ConfigVariables> sources)
    {
        ConfigVariables? result = null;
        for (int i = sources.Length - 1; i >= 0; i--)
        {
            if (sources[i] is not { } source)
            {
                continue;
            }
            result = result is null ? source : source.WithTail(result);
        }
        return result ?? Empty;
    }

    /// <summary>尝试取变量值。</summary>
    /// <param name="name">变量名（大小写不敏感）。</param>
    /// <param name="value">命中的值；未命中为 null。</param>
    /// <returns>是否命中。</returns>
    public bool TryGet(string name, out string? value)
    {
        ConfigVariables? current = this;
        while (current is not null)
        {
            if (current._values.TryGetValue(name, out string? found))
            {
                value = found;
                return true;
            }
            current = current._next;
        }
        value = null;
        return false;
    }

    private ConfigVariables WithTail(ConfigVariables tail)
        => _next is null
            ? new ConfigVariables(_values, tail)
            : new ConfigVariables(_values, _next.WithTail(tail));
}
