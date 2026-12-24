using Aix.Hosting.Configs;
using Xunit;

namespace Aix.Hosting.Tests;

// [node] 段的校验：必填缺的、范围不对的，一次全报出来，不抛异常，由调用方决定怎么报
public sealed class NodeSectionTests
{
    [Fact]
    public void 校验_必填缺失和范围不对_一次报全()
    {
        // name 没写; id、adminPort 没写就是 0, 不合法
        var ok = new NodeSection { Type = "game", Manifest = "manifest.toml" }.Validate(out var messages);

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
        var section = new NodeSection { Type = "game", Id = 1, Name = "g1", AdminPort = 65535, Manifest = "manifest.toml" };
        Assert.True(section.Validate(out _));
        Assert.False((section with { AdminPort = 65536 }).Validate(out var messages));
        Assert.Equal("'node.adminPort' must not exceed 65535", Assert.Single(messages));
    }

    [Fact]
    public void 校验_配齐了_通过()
    {
        var ok = new NodeSection { Type = "game", Id = 1, Name = "g1", AdminPort = 8500, Manifest = "manifest.toml" }
            .Validate(out var messages);

        Assert.True(ok);
        Assert.Empty(messages);
    }
}
