using System.Text;

namespace Aix.Conf;

/// <summary>
/// 用指定的变量值替换字符串中的 <c>${VAR}</c> 占位符。
/// 说明：<c>${VAR:-默认值}</c> 只在变量未定义时使用默认值，变量值为空字符串时不会替换成默认值。默认值也可以为空。
/// 说明：<c>$$</c> 表示字面上的 <c>$</c>。变量未定义又没有默认值时抛出 <see cref="ConfigException"/>。
/// 注意：占位符以第一个右花括号结束，不能嵌套。只展开一遍，变量值里的 <c>${...}</c> 会原样保留，避免循环引用。
/// </summary>
public static class Expander
{
    /// <summary>展开输入字符串中的所有占位符。</summary>
    /// <param name="input">待展开字符串。</param>
    /// <param name="variables">按优先级查找变量的来源。</param>
    /// <returns>展开后的字符串；不含美元符号时返回原字符串。</returns>
    public static string Expand(string input, Variables variables)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(variables);

        if (!input.Contains('$')) return input;

        var sb = new StringBuilder(input.Length + 16);
        var i = 0;
        while (i < input.Length)
        {
            var c = input[i];
            if (c != '$')
            {
                sb.Append(c);
                i++;
                continue;
            }

            // 先识别转义，避免把 $${A} 中的第二个美元符号当成占位符的开头。
            if (i + 1 < input.Length && input[i + 1] == '$')
            {
                sb.Append('$');
                i += 2;
                continue;
            }

            if (i + 1 < input.Length && input[i + 1] == '{')
            {
                var end = input.IndexOf('}', i + 2);
                if (end < 0) throw new ConfigException($"Unclosed placeholder: \"{input}\"");
                var body = input.Substring(i + 2, end - i - 2);
                var (name, hasDefault, defaultValue) = SplitBody(body, input);

                if (!variables.TryGet(name, out var value))
                {
                    if (!hasDefault) throw new ConfigException($"Undefined config variable: ${{{name}}}");
                    value = defaultValue;
                }

                sb.Append(value);
                i = end + 1;
                continue;
            }

            sb.Append('$');
            i++;
        }

        return sb.ToString();
    }

    // 从占位符中分出变量名和默认值，区分未指定默认值和默认值为空字符串。
    private static (string Name, bool HasDefault, string Default) SplitBody(string body, string input)
    {
        var sep = body.IndexOf(":-", StringComparison.Ordinal);
        if (sep > 0) return (body[..sep], true, body[(sep + 2)..]);
        if (sep == 0) throw new ConfigException($"Placeholder variable name is empty: \"{input}\"");
        if (body.Length == 0) throw new ConfigException($"Placeholder variable name is empty: \"{input}\"");
        return (body, false, "");
    }
}
