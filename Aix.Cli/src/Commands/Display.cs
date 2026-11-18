namespace Aix.Cli.Commands;

// 终端排字按"显示列"算,不按字符数:CJK 汉字/全角标点占 2 列,ASCII 占 1 列。
// 帮助页的表格靠垫空格对齐列,必须按显示宽度垫,否则中英文混排时列会错位。
// BMP 里的 emoji(✅⚽ 等)按 1 列算是有意的近似:主流终端渲染成 2 列,真出现了再补区段
internal static class Display
{
    // East Asian Width 的"宽字符"区段(近似);零宽/组合字符不追究,帮助页场景碰不到
    private static readonly (int Lo, int Hi)[] Wide =
    [
        (0x1100, 0x115F), // 谚文字母
        (0x2E80, 0x303E), // CJK 部首/符号/标点(。、「」等)
        (0x3041, 0x33FF), // 平假名/片假名/注音/CJK 兼容
        (0x3400, 0x4DBF), // CJK 扩展 A
        (0x4E00, 0x9FFF), // CJK 统一汉字
        (0xA000, 0xA4CF), // 彝文
        (0xAC00, 0xD7A3), // 谚文音节
        (0xF900, 0xFAFF), // CJK 兼容汉字
        (0xFE30, 0xFE4F), // CJK 兼容形式
        (0xFF00, 0xFF60), // 全角形式(全角数字/字母/标点)
        (0xFFE0, 0xFFE6), // 全角符号(￥等)
    ];

    // 该串在终端占几列;代理对(emoji 等增补平面字符)按 2 列近似
    public static int Width(string s)
    {
        var width = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1]))
            {
                width += 2;
                i++;
            }
            else
            {
                width += IsWide(s[i]) ? 2 : 1;
            }
        }

        return width;
    }

    // 垫到指定显示列宽:短了补空格;超宽不截断(列宽由调用方取全表最宽,正常不会超)
    public static string Pad(string s, int width)
    {
        return s + new string(' ', Math.Max(0, width - Width(s)));
    }

    private static bool IsWide(char c)
    {
        foreach (var (lo, hi) in Wide)
            if (c >= lo && c <= hi)
                return true;
        return false;
    }
}
