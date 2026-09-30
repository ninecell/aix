using System.Text;

namespace Loshu.Config;

/// <summary>
/// <c>${VAR}</c> 变量插值：数据格式（TOML 等）不具备代码能力，用本机制补齐其环境变量缺口。
/// 语法：<c>${VAR}</c> 取变量；<c>${VAR:-默认}</c> 未定义时用默认（默认可为空串）；
/// <c>$$</c> 转义字面 <c>$</c>；未定义且无默认抛 <see cref="ConfigException"/>（fail-fast）。
/// 只做单次展开：变量值里再含 <c>${...}</c> 不递归（避免注入环）。
/// </summary>
public static class ConfigExpander
{
    /// <summary>展开输入字符串中的所有占位符。</summary>
    /// <param name="input">待展开字符串。</param>
    /// <param name="variables">变量解析链。</param>
    /// <returns>展开后的字符串；无占位符时原样返回。</returns>
    public static string Expand(string input, ConfigVariables variables)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(variables);

        if (!input.Contains('$'))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length + 16);
        int i = 0;
        while (i < input.Length)
        {
            char c = input[i];
            if (c != '$')
            {
                sb.Append(c);
                i++;
                continue;
            }

            // $$ → 字面 $
            if (i + 1 < input.Length && input[i + 1] == '$')
            {
                sb.Append('$');
                i += 2;
                continue;
            }

            if (i + 1 < input.Length && input[i + 1] == '{')
            {
                int end = input.IndexOf('}', i + 2);
                if (end < 0)
                {
                    throw new ConfigException($"Unclosed placeholder: \"{input}\"");
                }
                string body = input.Substring(i + 2, end - i - 2);
                (string name, bool hasDefault, string defaultValue) = SplitBody(body, input);

                if (!variables.TryGet(name, out string? value))
                {
                    if (!hasDefault)
                    {
                        throw new ConfigException($"Undefined config variable: ${{{name}}}");
                    }
                    value = defaultValue;
                }
                sb.Append(value);
                i = end + 1;
                continue;
            }

            // 裸 $ 不参与任何语法，按字面处理
            sb.Append('$');
            i++;
        }
        return sb.ToString();
    }

    private static (string Name, bool HasDefault, string Default) SplitBody(string body, string input)
    {
        int sep = body.IndexOf(":-", StringComparison.Ordinal);
        if (sep > 0)
        {
            return (body[..sep], true, body[(sep + 2)..]);
        }
        if (sep == 0)
        {
            throw new ConfigException($"Placeholder variable name is empty: \"{input}\"");
        }
        if (body.Length == 0)
        {
            throw new ConfigException($"Placeholder variable name is empty: \"{input}\"");
        }
        return (body, false, "");
    }
}
