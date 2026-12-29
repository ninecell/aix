using Aix.Hosting.Configs;
using Xunit;

namespace Aix.Hosting.Tests;

// 节点配置有多处错误时，应一次返回所有缺失项和超出范围的值。
public sealed class NodeSectionTests
{
    [Fact]
    public void 校验_必填缺失和范围不对_一次报全()
    {
        // 未填写的整数默认为 0，因此这份配置同时存在必填项缺失和数值越界。
        var ok = new NodeSection { Type = "game" }.Validate(out var messages);

        Assert.False(ok);
        Assert.Equal(new[]
        {
            "'node.name' is required",
            "'node.id' must be greater than 0",
            "'node.adminPort' must be greater than 0"
        }, messages);
    }

    [Fact]
    public void 管理端口_允许65535_拒绝超出范围的值()
    {
        var section = new NodeSection { Type = "game", Id = 1, Name = "g1", AdminPort = 65535 };
        Assert.True(section.Validate(out _));
        Assert.False((section with { AdminPort = 65536 }).Validate(out var messages));
        Assert.Equal("'node.adminPort' must not exceed 65535", Assert.Single(messages));
    }

    [Fact]
    public void 编排不能更换节点身份模式和端口()
    {
        var node = new NodeSection { Type = "game", Id = 1, Name = "g1", AdminPort = 8500 };
        node.CheckUnchanged(node with { Type = "GAME" });
        Assert.Throws<Conf.ConfigException>(() => node.CheckUnchanged(node with { Type = "login" }));
        Assert.Throws<Conf.ConfigException>(() => node.CheckUnchanged(node with { Mode = Modes.Dev }));
        Assert.Throws<Conf.ConfigException>(() => node.CheckUnchanged(node with { AdminPort = 8501 }));
    }

    [Fact]
    public void 校验_配齐了_通过()
    {
        var ok = new NodeSection { Type = "game", Id = 1, Name = "g1", AdminPort = 8500 }
            .Validate(out var messages);

        Assert.True(ok);
        Assert.Empty(messages);
    }
}
