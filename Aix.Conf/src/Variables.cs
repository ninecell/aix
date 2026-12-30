using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Aix.Conf;

/// <summary>
/// 为配置字符串中的 <c>${VAR}</c> 提供变量值，变量名不区分大小写。
/// 可以从环境变量（<see cref="FromEnvironment"/>）、命令行参数（<see cref="FromArgs"/>）
/// 或字典（<see cref="FromDictionary"/>）取值，也可以用 <see cref="Chain"/> 指定多个来源的查找顺序。
/// </summary>
public sealed class Variables
{
    // 保存创建此变量源时取得的值。
    private readonly Dictionary<string, string> _values;
    // 当前来源没有该变量时，继续查找的下一个来源。
    private readonly Variables? _next;

    // 用一组变量和可选的后备来源创建变量源。
    private Variables(Dictionary<string, string> values, Variables? next)
    {
        _values = values;
        _next = next;
    }

    /// <summary>空变量源：任何变量都取不到。</summary>
    public static Variables Empty { get; } = new([], null);

    /// <summary>复制当前进程的环境变量，之后的环境变化不会影响已取得的值。</summary>
    public static Variables FromEnvironment()
    {
        var env = Environment.GetEnvironmentVariables();
        var values = new Dictionary<string, string>(env.Count, StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in env) values[(string)entry.Key] = (string?)entry.Value ?? "";
        return new Variables(values, null);
    }

    /// <summary>
    /// 从命令行提取 <c>--var NAME=VALUE</c> 指定的变量，忽略其他参数。
    /// 说明：以第一个等号分隔变量名和值，同名变量以后一次为准。变量名不能为空，值可以为空。
    /// </summary>
    /// <param name="args">完整命令行参数列表。</param>
    public static Variables FromArgs(IReadOnlyList<string> args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != "--var") continue;
            if (i + 1 >= args.Count) throw new ConfigException("--var expects a following NAME=VALUE argument");
            var pair = args[i + 1];
            var eq = pair.IndexOf('=');
            if (eq <= 0) throw new ConfigException($"--var argument must be in NAME=VALUE form, got \"{pair}\"");
            values[pair[..eq]] = pair[(eq + 1)..];
            i++;
        }

        return new Variables(values, null);
    }

    /// <summary>
    /// 复制字典中的变量，之后修改原字典不会影响查找结果。
    /// 注意：字典中存在仅大小写不同的变量名时会抛出 <see cref="ArgumentException"/>。
    /// </summary>
    public static Variables FromDictionary(IReadOnlyDictionary<string, string> values)
    {
        return new Variables(new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase), null);
    }

    /// <summary>
    /// 按传入顺序组合变量源，优先使用第一个定义了该变量的来源，跳过 null。
    /// 说明：嵌套组合保留原有顺序，例如 <c>Chain(Chain(a, b), c)</c> 等价于 <c>Chain(a, b, c)</c>。
    /// </summary>
    /// <param name="sources">按优先级降序排列的变量源。</param>
    public static Variables Chain(params ReadOnlySpan<Variables> sources)
    {
        Variables? result = null;
        for (var i = sources.Length - 1; i >= 0; i--)
        {
            if (sources[i] is not { } source) continue;
            result = result is null ? source : source.WithTail(result);
        }

        return result ?? Empty;
    }

    /// <summary>尝试取变量值。</summary>
    /// <param name="name">变量名（大小写不敏感）。</param>
    /// <param name="value">命中的值；未命中为 null。</param>
    /// <returns>是否命中。</returns>
    public bool TryGet(string name, [MaybeNullWhen(false)] out string value)
    {
        var current = this;
        while (current is not null)
        {
            if (current._values.TryGetValue(name, out var found))
            {
                value = found;
                return true;
            }

            current = current._next;
        }

        value = null;
        return false;
    }

    // 把新的后备来源接在现有查找顺序之后，返回新组合，不改动原来的变量源。
    private Variables WithTail(Variables tail)
    {
        return _next is null
            ? new Variables(_values, tail)
            : new Variables(_values, _next.WithTail(tail));
    }
}
