using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Aix.Conf;

/// <summary>把配置段的默认值和属性说明写成 TOML 样本，不修改传入的实例。</summary>
internal static class Templates
{
    // 生成配置段的样本，优先使用新实例的默认值。
    // 说明：Section 是引用类型，成功创建的实例不会是 null。若没有公共无参构造函数或构造函数抛出异常，改用传入实例的值。
    internal static string Build(Section section)
    {
        Section defaults;
        try
        {
            defaults = (Section)Activator.CreateInstance(section.GetType())!;
        }
        catch (MissingMethodException)
        {
            defaults = section;
        }
        catch (TargetInvocationException)
        {
            defaults = section;
        }

        var sb = new StringBuilder();
        AppendBody(sb, defaults, TomlKey(section.SectionName));
        return sb.ToString();
    }

    // 写出当前表及其子表。
    // 注意：[a] 的直属键要写在 [a.b] 之前，否则会被解析成子表里的键。
    private static void AppendBody(StringBuilder sb, object container, string path)
    {
        sb.AppendLine($"[{path}]");

        List<(string key, object value, ItemAttribute? item)> tables = [];
        foreach (var (key, value, item) in Section.Entries(container))
        {
            if (value is null) continue; // TOML 不支持 null。
            if (FormatValue(value) is { } inline)
            {
                AppendComment(sb, item);
                sb.AppendLine($"{TomlKey(key)} = {inline}");
                continue;
            }

            // 对象和字典可以改写成子表，无法逐项表示的数组则要整项跳过，避免样本缺少部分元素。
            if (value is not IList) tables.Add((key, value, item));
        }

        foreach (var (key, value, item) in tables)
        {
            sb.AppendLine();
            AppendComment(sb, item);
            // 只给当前键加引号，避免把键里的点误当作层级分隔符。
            AppendBody(sb, value, $"{path}.{TomlKey(key)}");
        }
    }

    // 为配置项或子表写入说明和必填标记，每行都加上 #，空行也不例外。
    // 说明：多行字符串可能保留源文件的回车符，先统一换行，避免输出多余的回车。
    private static void AppendComment(StringBuilder sb, ItemAttribute? item)
    {
        if (item is null) return;
        var text = item.Required ? $"{item.Desc}（必填）" : item.Desc;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            sb.AppendLine(line.Length == 0 ? "#" : $"# {line}");
    }

    // 把值格式化为一行 TOML 文本。不能写成单行值时返回 null。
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
            IFormattable n => n.ToString(null, CultureInfo.InvariantCulture),
            IList list => InlineArray(list),
            _ => null
        };
    }

    // 把列表写成行内数组。任一元素无法表示时返回 null。
    private static string? InlineArray(IList list)
    {
        var elements = new string?[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            var element = list[i];
            elements[i] = element is null ? null : FormatValue(element);
        }

        return elements.Any(i => i is null) ? null : $"[{string.Join(", ", elements)}]";
    }

    // 给不能直接写入 TOML 的键名加引号，例如空键名或含点的键名。
    private static string TomlKey(string key)
    {
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? key
            : Quote(key);
    }

    // 把文本写成带双引号的 TOML 字符串，转义反斜杠、双引号和控制字符。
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
