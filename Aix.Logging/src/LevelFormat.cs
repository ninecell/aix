using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// {Level} 字段的格式化，规则对齐 Serilog 4.4.0 的 LevelOutputFormat：
// u/w/t 后跟 1~2 位宽度取定长缩写（u 全大写、w 全小写、t 首字母大写），宽度超过全名长度给全名，宽度 0 给空串；
// 其余写法（不写格式、只写宽度、u/w/t 不带宽度）都渲染完整级别名，其中单独的 u 转全大写、单独的 w 转全小写。
internal static class LevelFormat
{
    private static readonly string[][] Upper =
    [
        ["V", "VB", "VRB", "VERB", "VERBO", "VERBOS", "VERBOSE"],
        ["D", "DE", "DBG", "DBUG", "DEBUG"],
        ["I", "IN", "INF", "INFO", "INFOR", "INFORM", "INFORMA", "INFORMAT", "INFORMATI", "INFORMATIO", "INFORMATION"],
        ["W", "WN", "WRN", "WARN", "WARNI", "WARNIN", "WARNING"],
        ["E", "ER", "ERR", "EROR", "ERROR"],
        ["F", "FA", "FTL", "FATL", "FATAL"]
    ];

    private static readonly string[][] Title =
    [
        ["V", "Vb", "Vrb", "Verb", "Verbo", "Verbos", "Verbose"],
        ["D", "De", "Dbg", "Dbug", "Debug"],
        ["I", "In", "Inf", "Info", "Infor", "Inform", "Informa", "Informat", "Informati", "Informatio", "Information"],
        ["W", "Wn", "Wrn", "Warn", "Warni", "Warnin", "Warning"],
        ["E", "Er", "Err", "Eror", "Error"],
        ["F", "Fa", "Ftl", "Fatl", "Fatal"]
    ];

    private static readonly string[][] Lower =
        Title.Select(row => row.Select(name => name.ToLowerInvariant()).ToArray()).ToArray();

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
