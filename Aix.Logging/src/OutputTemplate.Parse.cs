using System.Globalization;
using System.Text;

namespace Aix.Logging;

// 将输出模板拆分为普通文本和字段。
internal sealed partial class OutputTemplate
{
    // 将日志输出格式解析为可复用的模板，供校验配置和格式化控制台日志时使用。
    // 说明：用 {{ 和 }} 表示大括号，字段可写成 {字段名,宽度:格式}，宽度和格式均可省略。
    // 注意：无法解析的占位符会按原文输出。
    public static OutputTemplate Parse(string template)
    {
        var tokens = new List<Token>();
        var literal = new StringBuilder();
        var i = 0;

        while (i < template.Length)
            i = ReadNext(template, i, tokens, literal);

        FlushLiteral(tokens, literal);
        return new OutputTemplate([.. tokens]);
    }

    // 读取一个字符、转义符或占位符，返回下一次读取的位置。
    private static int ReadNext(string template, int index, List<Token> tokens, StringBuilder literal)
    {
        var ch = template[index];
        if ((ch == '{' || ch == '}') && index + 1 < template.Length && template[index + 1] == ch)
        {
            literal.Append(ch);
            return index + 2;
        }

        if (ch == '{') return ReadPlaceholder(template, index, tokens, literal);

        literal.Append(ch);
        return index + 1;
    }

    // 读取占位符并返回下一个字符的位置，遇到无效占位符时保留原文。
    private static int ReadPlaceholder(string template, int open, List<Token> tokens, StringBuilder literal)
    {
        var close = template.IndexOf('}', open + 1);
        if (close < 0)
        {
            literal.Append(template, open, template.Length - open);
            return template.Length;
        }

        var token = ParsePlaceholder(template.AsSpan(open + 1, close - open - 1));
        if (token is null)
        {
            literal.Append(template, open, close - open + 1);
        }
        else
        {
            FlushLiteral(tokens, literal);
            tokens.Add(token.Value);
        }

        return close + 1;
    }

    // 把累积的普通文本合并成一段，保留它与字段的先后顺序。
    private static void FlushLiteral(List<Token> tokens, StringBuilder literal)
    {
        if (literal.Length == 0) return;
        tokens.Add(new Token(TokenKind.Literal, literal.ToString(), null, 0));
        literal.Clear();
    }

    // 解析大括号内的字段定义，名称或对齐宽度无效时返回 null。
    private static Token? ParsePlaceholder(ReadOnlySpan<char> tag)
    {
        if (!TrySplit(tag, out var name, out var format, out var alignment)) return null;
        if (name.Length == 0 || !IsName(name)) return null;

        // 宽度允许负号但不允许正号；对齐时需要取反，因此不能接受 int.MinValue。
        var width = 0;
        if (!alignment.IsEmpty &&
            (alignment[0] == '+' ||
             !int.TryParse(alignment, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out width) ||
             width == int.MinValue))
            return null;

        var kind = name switch
        {
            "Timestamp" => TokenKind.Timestamp,
            "Level" => TokenKind.Level,
            "SourceContext" => TokenKind.SourceContext,
            "Message" => TokenKind.Message,
            "Exception" => TokenKind.Exception,
            "NewLine" => TokenKind.NewLine,
            "MessageTemplate" => TokenKind.MessageTemplate,
            _ => TokenKind.Property
        };
        return new Token(kind, name.ToString(), format.IsEmpty ? null : format.ToString(), width);
    }

    // 拆出字段名、格式和对齐宽度，逗号后缺少对齐宽度时返回 false。
    private static bool TrySplit(
        ReadOnlySpan<char> tag,
        out ReadOnlySpan<char> name,
        out ReadOnlySpan<char> format,
        out ReadOnlySpan<char> alignment)
    {
        var formatAt = tag.IndexOf(':');
        var alignAt = tag.IndexOf(',');
        name = tag;
        format = ReadOnlySpan<char>.Empty;
        alignment = ReadOnlySpan<char>.Empty;

        if (formatAt < 0 && alignAt < 0) return true;
        // 冒号后的逗号属于格式的一部分，不能当作对齐宽度的分隔符。
        if (alignAt < 0 || (formatAt >= 0 && alignAt > formatAt))
        {
            name = tag[..formatAt];
            format = tag[(formatAt + 1)..];
            return true;
        }

        name = tag[..alignAt];
        if (formatAt < 0)
        {
            if (alignAt == tag.Length - 1) return false;
            alignment = tag[(alignAt + 1)..];
            return true;
        }

        if (alignAt == formatAt - 1) return false;
        alignment = tag[(alignAt + 1)..formatAt];
        format = tag[(formatAt + 1)..];
        return true;
    }

    // 判断字段名是否合法，纯数字的位置参数也有效。
    // 说明：名称可用点号分段，每段以字母或下划线开头，后面还可使用数字。
    private static bool IsName(ReadOnlySpan<char> name)
    {
        if (char.IsDigit(name[0])) return name.IndexOfAnyExcept("0123456789") < 0;

        var begin = true;
        foreach (var c in name)
        {
            if (begin)
            {
                if (!char.IsLetter(c) && c != '_') return false;
                begin = false;
            }
            else if (c == '.')
            {
                begin = true;
            }
            else if (!char.IsLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return !begin;
    }
}
