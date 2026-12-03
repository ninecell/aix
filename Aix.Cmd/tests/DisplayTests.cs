using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cmd.Tests;

// 显示宽度与垫宽:CJK/全角占 2 列,帮助页的列对齐全靠它
public class DisplayTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("abc", 3)]
    [InlineData("分组", 4)]
    [InlineData("分组demo", 8)]
    [InlineData("！", 2)] // 全角标点
    [InlineData("、", 2)] // CJK 标点
    [InlineData("￥", 2)] // 全角符号
    [InlineData("A１", 3)] // 半角字母 + 全角数字
    [InlineData("🎮", 2)] // 代理对按 2 列近似
    [InlineData("ᄀ", 2)] // 谚文字母
    [InlineData("あ", 2)] // 平假名
    [InlineData("㐀", 2)] // CJK 扩展 A
    [InlineData("ꀀ", 2)] // 彝文
    [InlineData("가", 2)] // 谚文音节
    [InlineData("豈", 2)] // CJK 兼容汉字
    [InlineData("︰", 2)] // CJK 兼容形式
    [InlineData("aあ", 3)] // 半角与宽字符混排
    [InlineData("\u0301", 1)] // 组合字符不在区段表里:按 1 列算(不追究)
    public void 宽度_按显示列计(string s, int expected)
    {
        Assert.Equal(expected, Display.Width(s));
    }

    [Fact]
    public void 垫宽_短了补空格超宽不截断()
    {
        Assert.Equal("a  ", Display.Pad("a", 3));
        Assert.Equal("分 ", Display.Pad("分", 3));
        Assert.Equal("abcd", Display.Pad("abcd", 2));
        // 列宽为零/负数是调用方算错的形状:只保证不炸、不多垫
        Assert.Equal("ab", Display.Pad("ab", 0));
        Assert.Equal("ab", Display.Pad("ab", -1));
    }
}
