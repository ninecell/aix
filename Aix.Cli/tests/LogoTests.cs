using System.IO;
using Aix.Cli;
using Xunit;

namespace Aix.Cli.Tests;

public class LogoTests
{
    // stdout 被重定向时不打 logo:管道/文件/命令替换拿走的是数据,字符画混进去就脏了。
    // Logger 每次现取 Console.Out,SetOut 换流截得住输出——早退若被撤掉,字符画会落进 writer 变红
    [Fact]
    public void 打印_stdout重定向时不输出()
    {
        var writer = new StringWriter();
        var old = Console.Out;
        Console.SetOut(writer);
        try
        {
            Logo.Print();
        }
        finally
        {
            Console.SetOut(old);
        }

        Assert.Empty(writer.ToString());
    }

    // 上色只允许插入颜色序列:把所有颜色序列删掉后必须一字不差还原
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

    // 到了下一种颜色的起始列直接换成它(中间不插复位);换行后列号从 0 重新数。
    // 字符画的换行跟源文件走,Windows 检出时是 \r\n,这里用 \r\n
    [Fact]
    public void 上色_笔画按所在列用对应的颜色()
    {
        var colored = Logo.Colorize("ab c\r\nabc", [(0, Logo.Color256(51)), (2, Logo.Color256(205))]);

        Assert.Equal(
            "\x1b[38;5;51mab\x1b[0m \x1b[38;5;205mc\x1b[0m\r\n" +
            "\x1b[38;5;51mab\x1b[38;5;205mc\x1b[0m",
            colored);
    }

    // 第一种颜色的起始列之前的笔画不着色,保持终端默认色
    [Fact]
    public void 上色_第一种颜色的起始列之前不上色()
    {
        var colored = Logo.Colorize("ab", [(1, Logo.Color256(51))]);

        Assert.Equal("a\x1b[38;5;51mb\x1b[0m", colored);
    }

    // 列平均分给各种颜色:第 k 种(k 和列都从 0 数)从第 k × 宽度 ÷ 颜色数 列开始,除不尽时向下取整
    [Fact]
    public void 铺开_按宽度把列平均分给各种颜色()
    {
        (int Column, string Color)[] expected =
            [(0, "\x1b[38;5;51m"), (2, "\x1b[38;5;44m"), (5, "\x1b[38;5;37m"), (7, "\x1b[38;5;30m")];

        Assert.Equal(expected, Logo.Spread([51, 44, 37, 30], 10));
    }
}
