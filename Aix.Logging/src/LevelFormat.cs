using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 按输出模板中的 {Level} 格式显示日志级别。
internal static class LevelFormat
{
    // 按级别和宽度排列的大写名称，最后一项是全名。
    private static readonly string[][] Upper =
    [
        ["V", "VB", "VRB", "VERB", "VERBO", "VERBOS", "VERBOSE"],
        ["D", "DE", "DBG", "DBUG", "DEBUG"],
        ["I", "IN", "INF", "INFO", "INFOR", "INFORM", "INFORMA", "INFORMAT", "INFORMATI", "INFORMATIO", "INFORMATION"],
        ["W", "WN", "WRN", "WARN", "WARNI", "WARNIN", "WARNING"],
        ["E", "ER", "ERR", "EROR", "ERROR"],
        ["F", "FA", "FTL", "FATL", "FATAL"]
    ];

    // 首字母大写的级别名称。
    private static readonly string[][] Title =
    [
        ["V", "Vb", "Vrb", "Verb", "Verbo", "Verbos", "Verbose"],
        ["D", "De", "Dbg", "Dbug", "Debug"],
        ["I", "In", "Inf", "Info", "Infor", "Inform", "Informa", "Informat", "Informati", "Informatio", "Information"],
        ["W", "Wn", "Wrn", "Warn", "Warni", "Warnin", "Warning"],
        ["E", "Er", "Err", "Eror", "Error"],
        ["F", "Fa", "Ftl", "Fatl", "Fatal"]
    ];

    // 全小写的级别名称。
    private static readonly string[][] Lower =
        Title.Select(row => row.Select(name => name.ToLowerInvariant()).ToArray()).ToArray();

    // 返回指定格式的级别名或缩写。
    // 说明：u 表示大写，w 表示小写，t 表示首字母大写，后面可加一到两位数字指定宽度。
    // 说明：宽度为 0 时返回空字符串；省略宽度或宽度超过全名长度时返回全名。
    public static string Format(LogLevel level, string? format)
    {
        var index = (int)level;
        if ((uint)index >= Upper.Length) return level.ToString();

        if (format is { Length: 2 or 3 })
        {
            var width = format[1] - '0';
            if (format.Length == 3) width = width * 10 + (format[2] - '0');
            if (width < 1) return "";

            var table = format[0] switch
            {
                'u' => Upper,
                'w' => Lower,
                't' => Title,
                _ => null
            };
            if (table is not null)
            {
                var names = table[index];
                return names[Math.Min(width, names.Length) - 1];
            }
        }

        return format switch
        {
            "u" => Upper[index][^1],
            "w" => Lower[index][^1],
            _ => Title[index][^1]
        };
    }
}
