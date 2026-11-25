using System.IO;
using Aix.Cli;
using Xunit;

namespace Aix.Cli.Tests;

public class LogoTests
{
    // stdout 被重定向时不打 logo:管道/文件/命令替换拿走的是数据,九行字符画混进去就脏了。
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

    // 上色只允许碰 ▄ 和 █:把两种序列删掉后必须一字不差还原
    [Fact]
    public void 上色_删除颜色序列后与原文一字不差()
    {
        var art = " ▄▒█ x\n▒▄▒\n";
        var colored = Logo.Colorize(art, 0x17, 0x5E, 0x43);

        var stripped = colored.Replace("\x1b[38;2;23;94;67m", "").Replace("\x1b[0m", "");
        Assert.Equal(art, stripped);
    }

    [Fact]
    public void 上色_连续目标字符共用一个开序列()
    {
        var colored = Logo.Colorize("a▄█b█c", 1, 2, 3);

        Assert.Equal("a\x1b[38;2;1;2;3m▄█\x1b[0mb\x1b[38;2;1;2;3m█\x1b[0mc", colored);
    }

    [Fact]
    public void 上色_结尾是目标字符时也要复位()
    {
        var colored = Logo.Colorize("x▄", 1, 2, 3);

        Assert.Equal("x\x1b[38;2;1;2;3m▄\x1b[0m", colored);
    }
}
