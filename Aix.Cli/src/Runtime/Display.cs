namespace Aix.Cli.Runtime;

// 按终端显示宽度对齐帮助页中的文字。
// 说明：这是近似计算。零宽字符、组合字符和部分表情符号的实际宽度可能因终端而异。
internal static class Display
{
    // 按两列计算的常见东亚宽字符范围。
    private static readonly (int Lo, int Hi)[] Wide =
    [
        (0x1100, 0x115F), // 谚文字母
        (0x2E80, 0x303E), // 中日韩文字的部首、符号和标点
        (0x3041, 0x33FF), // 假名、注音和中日韩兼容字符等
        (0x3400, 0x4DBF), // 中日韩统一表意文字扩展 A
        (0x4E00, 0x9FFF), // 中日韩统一表意文字
        (0xA000, 0xA4CF), // 彝文
        (0xAC00, 0xD7A3), // 谚文音节
        (0xF900, 0xFAFF), // 中日韩兼容表意文字
        (0xFE30, 0xFE4F), // 中日韩兼容形式
        (0xFF00, 0xFF60), // 全角数字、字母和标点等
        (0xFFE0, 0xFFE6) // 全角符号，如人民币符号
    ];

    // 估算字符串在终端中占用的列数。
    // 说明：宽字符和代理对各按两列计算，其他字符按一列计算。
    public static int Width(string s)
    {
        var width = 0;
        for (var i = 0; i < s.Length; i++)
            if (i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1]))
            {
                width += 2;
                i++;
            }
            else
            {
                width += IsWide(s[i]) ? 2 : 1;
            }

        return width;
    }

    // 在文本右侧补空格至指定显示宽度，超宽时保留原文。
    public static string Pad(string s, int width)
    {
        return s + new string(' ', Math.Max(0, width - Width(s)));
    }

    // 判断字符在终端中是否按两列计算。
    private static bool IsWide(char c)
    {
        foreach (var (lo, hi) in Wide)
            if (c >= lo && c <= hi)
                return true;
        return false;
    }
}
