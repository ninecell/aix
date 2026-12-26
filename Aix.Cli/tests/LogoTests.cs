using Xunit;

namespace Aix.Cli.Tests;

// 验证启动字符画在重定向时不显示，着色时保留原文和换行。
public class LogoTests
{
    // 重定向后的输出可能由脚本读取，不应混入字符画。
    [Fact]
    public void 渲染_stdout重定向时不输出()
    {
        Assert.Null(Logo.Render());
    }

    [Fact]
    public void 上色_删除颜色序列后与原文一字不差()
    {
        var art = " ▄▒█ x\r\n▒▄▒\r\n";
        var colored = Logo.Colorize(art, [(0, Logo.Color256(23)), (2, Logo.Color256(51))]);

        var stripped = colored
            .Replace("\x1b[38;5;23m", "")
            .Replace("\x1b[38;5;51m", "")
            .Replace("\x1b[0m", "");
        Assert.Equal(art, stripped);
    }

    [Fact]
    public void 上色_连续同色笔画共用一个开序列()
    {
        var colored = Logo.Colorize("a▄█ b█c", [(0, Logo.Color256(51))]);

        Assert.Equal("\x1b[38;5;51ma▄█\x1b[0m \x1b[38;5;51mb█c\x1b[0m", colored);
    }

    [Fact]
    public void 上色_结尾是笔画时也要复位()
    {
        var colored = Logo.Colorize(" x▄", [(0, Logo.Color256(51))]);

        Assert.Equal(" \x1b[38;5;51mx▄\x1b[0m", colored);
    }

    [Fact]
    public void 上色_全是空白时不加任何序列()
    {
        Assert.Equal(" \n", Logo.Colorize(" \n", [(0, Logo.Color256(51))]));
    }

    // 使用 Windows 的 \r\n 换行验证下一行从第零列开始着色，直接换色时不插入复位序列。
    [Fact]
    public void 上色_笔画按所在列用对应的颜色()
    {
        var colored = Logo.Colorize("ab c\r\nabc", [(0, Logo.Color256(51)), (2, Logo.Color256(205))]);

        Assert.Equal(
            "\x1b[38;5;51mab\x1b[0m \x1b[38;5;205mc\x1b[0m\r\n" +
            "\x1b[38;5;51mab\x1b[38;5;205mc\x1b[0m",
            colored);
    }

    [Fact]
    public void 上色_第一种颜色的起始列之前不上色()
    {
        var colored = Logo.Colorize("ab", [(1, Logo.Color256(51))]);

        Assert.Equal("a\x1b[38;5;51mb\x1b[0m", colored);
    }

    // 列宽不能整除颜色数时，各色的起始列向下取整。
    [Fact]
    public void 铺开_按宽度把列平均分给各种颜色()
    {
        (int Column, string Color)[] expected =
            [(0, "\x1b[38;5;51m"), (2, "\x1b[38;5;44m"), (5, "\x1b[38;5;37m"), (7, "\x1b[38;5;30m")];

        Assert.Equal(expected, Logo.Spread([51, 44, 37, 30], 10));
    }
}
