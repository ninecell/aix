using Xunit;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// 配置文件清单应保留路径的添加顺序，拒绝空路径时不能留下无效条目。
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
