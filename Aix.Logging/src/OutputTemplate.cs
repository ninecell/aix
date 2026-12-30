using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 提供格式化一条日志所需的类别、级别、消息、异常和时间。
internal readonly record struct LogEntry<TState>(
    string Category,
    LogLevel Level,
    TState State,
    Exception? Exception,
    Func<TState, Exception?, string> Formatter,
    DateTimeOffset Timestamp);

// 按指定格式把一条日志转换成控制台输出文本。
// 说明：支持 {Timestamp}、{Level}、{SourceContext}、{Message}、{Exception}、{NewLine} 和 {MessageTemplate}。
// 其他字段按名称查找日志属性，不单独处理 Serilog 的 UtcTimestamp、Properties、TraceId 和 SpanId。
// 注意：{Message} 使用日志自带的格式化方法，模板中的格式后缀不改变消息正文。内置控制台不会额外给字符串加引号，也不解析 @ 和 $ 前缀。
internal sealed partial class OutputTemplate
{
    // 按输出顺序保存的文本和字段。
    private readonly Token[] _tokens;

    // 用解析出的文本和字段创建模板，记录模板使用的消息占位符。
    private OutputTemplate(Token[] tokens)
    {
        _tokens = tokens;
        HasMessage = tokens.Any(t => t.Kind == TokenKind.Message);
        HasMessageTemplate = tokens.Any(t => t.Kind == TokenKind.MessageTemplate);
    }

    /// <summary>模板是否包含有效的 {Message} 占位符，转义后的文本不算。</summary>
    public bool HasMessage { get; }

    /// <summary>模板是否包含有效的 {MessageTemplate} 占位符。</summary>
    public bool HasMessageTemplate { get; }

    // 将一条日志的字段填入输出模板，生成控制台要写入的文本。
    // 说明：不会在末尾自动补换行，若要分行输出，请在模板中加入 {NewLine}。
    public string Render<TState>(in LogEntry<TState> entry)
    {
        var pairs = entry.State as IReadOnlyList<KeyValuePair<string, object?>>;
        var builder = new StringBuilder(128);

        foreach (var token in _tokens)
        {
            var start = builder.Length;
            if (Append(builder, token, in entry, pairs))
                Align(builder, start, token.Alignment);
        }

        return builder.ToString();
    }

    // 追加一段文本或字段值，返回是否需要按指定宽度对齐。
    // 说明：缺少属性或原始消息模板时不补空格。
    private static bool Append<TState>(
        StringBuilder builder,
        Token token,
        in LogEntry<TState> entry,
        IReadOnlyList<KeyValuePair<string, object?>>? pairs)
    {
        switch (token.Kind)
        {
            case TokenKind.Literal:
                builder.Append(token.Text);
                return true;
            case TokenKind.Timestamp:
                builder.Append(FormatFormattable(entry.Timestamp, token.Format));
                return true;
            case TokenKind.Level:
                builder.Append(LevelFormat.Format(entry.Level, token.Format));
                return true;
            case TokenKind.SourceContext:
                builder.Append(FormatString(entry.Category, token.Format));
                return true;
            case TokenKind.Message:
                builder.Append(entry.Formatter(entry.State, entry.Exception));
                return true;
            case TokenKind.Exception:
                AppendException(builder, entry.Exception);
                return true;
            case TokenKind.NewLine:
                builder.Append(Environment.NewLine);
                return true;
            case TokenKind.MessageTemplate:
                if (!TryFindProperty(pairs, "{OriginalFormat}", out var raw) || raw is not string original) return false;
                builder.Append(FormatString(original, token.Format));
                return true;
            case TokenKind.Property:
                return AppendProperty(builder, pairs, token.Text, token.Format);
            default:
                return true;
        }
    }

    // 追加指定属性的值，找不到属性时返回 false。
    // 说明：值为 null 的属性会输出字符串 "null"，仍参与对齐。
    private static bool AppendProperty(
        StringBuilder builder,
        IReadOnlyList<KeyValuePair<string, object?>>? pairs,
        string name,
        string? format)
    {
        if (!TryFindProperty(pairs, name, out var value)) return false;

        switch (value)
        {
            case null:
                builder.Append("null");
                break;
            case string text:
                builder.Append(FormatString(text, format));
                break;
            case IFormattable formattable when format is { Length: > 0 } && format != "l":
                builder.Append(FormatFormattable(formattable, format));
                break;
            default:
                builder.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }

        return true;
    }

    // 追加异常信息和换行符，没有异常时不输出。
    private static void AppendException(StringBuilder builder, Exception? exception)
    {
        if (exception is null) return;
        // 自定义异常的 ToString() 也可能抛错，仍需保留原异常的类型。
        try
        {
            builder.Append(exception);
        }
        catch (Exception e)
        {
            builder.Append($"[Exception.ToString() failed: {e.Message}] Original exception type: {exception.GetType().FullName}");
        }

        builder.Append(Environment.NewLine);
    }

    // 返回按指定大小写转换的文本，u 转大写，w 转小写，其他格式保留原文。
    private static string FormatString(string text, string? format)
    {
        return format switch
        {
            "u" => text.ToUpperInvariant(),
            "w" => text.ToLowerInvariant(),
            _ => text
        };
    }

    // 返回按指定格式转换的文本，格式无效时改用默认格式。
    private static string FormatFormattable(IFormattable value, string? format)
    {
        try
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return value.ToString(null, CultureInfo.InvariantCulture);
        }
    }

    // 用空格补齐字段宽度，正数右对齐，负数左对齐，超过宽度时不截断。
    private static void Align(StringBuilder builder, int start, int width)
    {
        var length = builder.Length - start;
        if (width > 0 && length < width)
            builder.Insert(start, " ", width - length);
        else if (width < 0 && length < -width)
            builder.Append(' ', -width - length);
    }

    // 查找指定属性并返回是否找到，同名属性取最后一个值。
    private static bool TryFindProperty(
        IReadOnlyList<KeyValuePair<string, object?>>? pairs,
        string name,
        out object? value)
    {
        if (pairs is not null)
            for (var i = pairs.Count - 1; i >= 0; i--)
                if (pairs[i].Key == name)
                {
                    value = pairs[i].Value;
                    return true;
                }

        value = null;
        return false;
    }

    // 区分普通文本、内置字段和日志属性。
    private enum TokenKind
    {
        Literal,
        Timestamp,
        Level,
        SourceContext,
        Message,
        Exception,
        NewLine,
        MessageTemplate,
        Property
    }

    // 表示模板中的一段文本或一个字段，包含原文或字段名、格式和对齐宽度。
    private readonly record struct Token(TokenKind Kind, string Text, string? Format, int Alignment);
}
