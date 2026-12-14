using System.Globalization;
using System.Text;

namespace Aix.Logging;

// 模板解析：把模板串切成字面段和字段段。
// 支持 {{ / }} 转义字面大括号、{字段名} / {字段名:格式} / {字段名,宽度} / {字段名,宽度:格式}；
// 写坏了的占位符（名字不合法、对齐宽度不合法、没写完的 {）原样当文本输出，不报错。
internal sealed partial class OutputTemplate
{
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

    private static int ReadPlaceholder(string template, int open, List<Token> tokens, StringBuilder literal)
    {
        var close = template.IndexOf('}', open + 1);
        // 没写完的 { 到结尾都当文本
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

    private static void FlushLiteral(List<Token> tokens, StringBuilder literal)
    {
        if (literal.Length == 0) return;
        tokens.Add(new Token(TokenKind.Literal, literal.ToString(), null, 0));
        literal.Clear();
    }

    // 写坏了的占位符返回 null，由调用方原样当文本输出
    private static Token? ParsePlaceholder(ReadOnlySpan<char> tag)
    {
        if (!TrySplit(tag, out var name, out var format, out var alignment)) return null;
        if (name.Length == 0 || !IsName(name)) return null;

        // 对齐宽度：可带负号的整数；不认正号，且拒绝 int.MinValue（取反会溢出）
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

    // 括号里的内容拆成字段名、对齐宽度、格式三段；{名字,} 和 {名字,:格式} 属于写坏了，返回 false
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

    // 字段名：字母或下划线开头，后面接字母、数字、下划线，可以用点号连成多段；纯数字（位置参数）也算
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
