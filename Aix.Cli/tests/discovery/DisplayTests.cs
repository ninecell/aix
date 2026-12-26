using Aix.Cli.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证中英文混排时的终端显示宽度和补空格规则。
public class DisplayTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("abc", 3)]
    [InlineData("分组", 4)]
    [InlineData("分组demo", 8)]
    [InlineData("！", 2)] // 全角标点
    [InlineData("、", 2)] // 中日韩标点
    [InlineData("￥", 2)] // 全角符号
    [InlineData("A１", 3)] // 半角字母 + 全角数字
    [InlineData("🎮", 2)] // 代理对按两列估算。
    [InlineData("ᄀ", 2)] // 谚文字母
    [InlineData("あ", 2)] // 平假名
    [InlineData("㐀", 2)] // 中日韩统一表意文字扩展 A
    [InlineData("ꀀ", 2)] // 彝文
    [InlineData("가", 2)] // 谚文音节
    [InlineData("豈", 2)] // 中日韩统一表意文字
    [InlineData("︰", 2)] // 中日韩兼容形式
    [InlineData("aあ", 3)] // 半角与宽字符混排
    [InlineData("\u0301", 1)] // 组合字符不在宽字符表内，按一列估算。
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
        // 列宽为零或负数时仍应保留原文，不额外补空格。
        Assert.Equal("ab", Display.Pad("ab", 0));
        Assert.Equal("ab", Display.Pad("ab", -1));
    }
}
