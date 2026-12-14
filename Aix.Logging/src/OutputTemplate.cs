using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 一条待渲染日志的完整输入，作为值类型参数在渲染内部传递，避免多参数签名与额外堆分配
internal readonly record struct LogEntry<TState>(
    string Category,
    LogLevel Level,
    TState State,
    Exception? Exception,
    Func<TState, Exception?, string> Formatter,
    DateTimeOffset Timestamp);

// 预解析输出模板：构造时把模板串切成字面段和字段段（见 OutputTemplate.Parse.cs），写日志时按段拼。
// 规则对齐 Serilog 4.4.0 的输出模板：
//   {Timestamp:格式}、{Level:格式}、{SourceContext}、{Message} / {Message:l}、{Exception}、{NewLine}、{MessageTemplate}，
//   其余名字取日志的事件属性（缺失时不输出且不补齐对齐空格，值为 null 时输出 "null"）。
// 轻量内置实现与 Serilog 的边界差异：{Message} 直接走 MEL formatter（字符串参数不加引号，不解析 @/$ 解构前缀），
// 且不支持 Serilog 专有字段（UtcTimestamp、Properties、TraceId、SpanId）。
internal sealed partial class OutputTemplate
{
    private readonly Token[] _tokens;

    private OutputTemplate(Token[] tokens)
    {
        _tokens = tokens;
        HasMessage = tokens.Any(t => t.Kind == TokenKind.Message);
        HasMessageTemplate = tokens.Any(t => t.Kind == TokenKind.MessageTemplate);
    }

    /// <summary>模板里是否包含真正的 {Message} 占位符（排除双大括号转义与写坏的占位符）。</summary>
    public bool HasMessage { get; }

    /// <summary>模板里是否包含真正的 {MessageTemplate} 占位符。</summary>
    public bool HasMessageTemplate { get; }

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

    // 返回值表示该字段是否参与对齐：缺失的事件属性 / 缺失的 MessageTemplate 跳过对齐（与 Serilog 一致）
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

    private static void AppendException(StringBuilder builder, Exception? exception)
    {
        if (exception is null) return;
        // 自定义 Exception.ToString() 抛错时兜底，避免一条日志把业务调用方打挂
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

    // 字符串属性只认 u（全大写）和 w（全小写），其余格式串不改变文本
    private static string FormatString(string text, string? format)
    {
        return format switch
        {
            "u" => text.ToUpperInvariant(),
            "w" => text.ToLowerInvariant(),
            _ => text
        };
    }

    // 按 .NET 格式串渲染；格式串写坏了（FormatException）退回不带格式，别让一条日志把写日志的调用方打挂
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

    // 对齐：宽度为正靠右（左边补空格），为负靠左（右边补空格）；已经够宽的不动
    private static void Align(StringBuilder builder, int start, int width)
    {
        var length = builder.Length - start;
        if (width > 0 && length < width)
            builder.Insert(start, " ", width - length);
        else if (width < 0 && length < -width)
            builder.Append(' ', -width - length);
    }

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

    // Text：字面段的原文，或字段名；Format：冒号后面的格式串；Alignment：逗号后面的对齐宽度，0 表示没写
    private readonly record struct Token(TokenKind Kind, string Text, string? Format, int Alignment);
}
