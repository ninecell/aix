using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Aix.Conf;

/// <summary>把配置段渲染成 toml 样本——Section.Sample() 的实现在这。不改动传入的配置段实例。</summary>
internal static class Templates
{
    // 默认值取属性声明时的初始值，新实例才有；没有无参构造、或无参构造自己抛了，退回当前实例
    internal static string Build(Section section)
    {
        Section defaults;
        try
        {
            defaults = (Section)Activator.CreateInstance(section.GetType())!;
        }
        catch (MissingMethodException)
        {
            defaults = section; // 没有无参构造
        }
        catch (TargetInvocationException)
        {
            defaults = section; // 无参构造自己抛了：实例已在手，退回用实例值
        }

        var sb = new StringBuilder();
        AppendBody(sb, defaults, TomlKey(section.SectionName));
        return sb.ToString();
    }

    // 写一个表：标量键值先写完，再写子表（toml 的规矩：[a] 的直属键必须排在 [a.b] 之前）
    private static void AppendBody(StringBuilder sb, object container, string path)
    {
        sb.AppendLine($"[{path}]");

        List<(string key, object value, ItemAttribute? item)> tables = [];
        foreach (var (key, value, item) in Section.Entries(container))
        {
            if (value is null) continue; // toml 没有 null，没默认值的键不进样本
            if (FormatValue(value) is { } inline)
            {
                AppendComment(sb, item);
                sb.AppendLine($"{TomlKey(key)} = {inline}");
                continue;
            }

            // 装不进一行的：对象和字典降级成子表，元素复杂的数组整个跳过；Item 跟着走，子表头上方也要出注释
            if (value is not IList) tables.Add((key, value, item));
        }

        foreach (var (key, value, item) in tables)
        {
            sb.AppendLine();
            AppendComment(sb, item);
            // path 逐段在拼的时候就走完 TomlKey：键带点只会被引号包住，不会被误当层级
            AppendBody(sb, value, $"{path}.{TomlKey(key)}");
        }
    }

    // 说明注释，标量键与子表头共用：Desc 值可以多行，逐行加 # 前缀（空行只出一个 #），
    // 否则第二行起裸进 toml 就不是注释了；先归一 \r\n，raw string 在 CRLF 源文件里会原样带进 \r
    private static void AppendComment(StringBuilder sb, ItemAttribute? item)
    {
        if (item is null) return;
        var text = item.Required ? $"{item.Desc}（必填）" : item.Desc;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            sb.AppendLine(line.Length == 0 ? "#" : $"# {line}");
    }

    // 值装得下一行就给出 toml 写法，装不下返回 null 交给子表逻辑
    private static string? FormatValue(object value)
    {
        return value switch
        {
            string s => Quote(s),
            bool b => b ? "true" : "false",
            char c => Quote(c.ToString()),
            Enum e => Quote(e.ToString()),
            DateTime t => Quote(t.ToString("O", CultureInfo.InvariantCulture)),
            DateTimeOffset t => Quote(t.ToString("O", CultureInfo.InvariantCulture)),
            DateOnly d => Quote(d.ToString("O", CultureInfo.InvariantCulture)),
            TimeOnly t => Quote(t.ToString("O", CultureInfo.InvariantCulture)),
            TimeSpan t => Quote(t.ToString("c", CultureInfo.InvariantCulture)),
            Guid g => Quote(g.ToString()),
            IFormattable n => n.ToString(null, CultureInfo.InvariantCulture), // 各种数值
            IList list => InlineArray(list),
            _ => null
        };
    }

    private static string? InlineArray(IList list)
    {
        var elements = new string?[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            var element = list[i]; // 收进局部：判空的 null 状态才能带到下一次使用
            elements[i] = element is null ? null : FormatValue(element);
        }

        return elements.Any(i => i is null) ? null : $"[{string.Join(", ", elements)}]";
    }

    private static string TomlKey(string key)
    {
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? key
            : Quote(key);
    }

    // toml 基本字符串：反斜杠和引号要转义；换行等控制字符直接写进去是非法 toml，须走 \n 或 \uXXXX
    private static string Quote(string s)
    {
        var sb = new StringBuilder(s.Length + 2).Append('"');
        foreach (var c in s)
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case <= (char)0x1f or (char)0x7f: sb.Append($"\\u{(int)c:x4}"); break;
                default: sb.Append(c); break;
            }

        return sb.Append('"').ToString();
    }
}
