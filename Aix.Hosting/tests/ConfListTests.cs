using Xunit;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// ConfList.Include:纯记账,只管收路径、按书写顺序留着;装载/去重都是 Booter+Config 的事
public class ConfListTests
{
    [Fact]
    public void 记账_顺序就是书写顺序()
    {
        var list = new ConfList();

        list.Include("conf/db.toml");
        list.Include("conf/game.toml");

        Assert.Equal(["conf/db.toml", "conf/game.toml"], list.Files);
    }

    [Fact]
    public void 空路径报错()
    {
        var list = new ConfList();

        var e = Assert.Throws<Exception>(() => list.Include("  "));

        Assert.Contains("config file path is required", e.Message);
        Assert.Empty(list.Files);
    }
}
