using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

// define a service.
[Service(Kind = "aix.Core.Tests.PlayerService")]
public partial class PlayerService : IService<int>
{
}

[Service(Kind = "aix.Core.Tests.GatewayService", Amount = 1, Depends = ["aix.Core.Tests.PlayerService"])]
internal sealed class GatewayService : IService<string>
{
}

// Kind 是空白串，用来验证启动期校验。
[Service(Kind = "   ")]
internal sealed class BlankKindService : IService<int>
{
}

// Amount 是负数，用来验证启动期校验。
[Service(Kind = "aix.Core.Tests.BadAmountService", Amount = -1)]
internal sealed class BadAmountService : IService<int>
{
}

// 没挂 [Service] 特性的普通类。
internal sealed class NoAttributeService : IService<int>
{
}

public class ServiceMetaTests
{
    [Fact]
    public void 默认值取回kind与空依赖()
    {
        var meta = ServiceMetaResolver.Resolve(typeof(PlayerService));

        Assert.Equal("aix.Core.Tests.PlayerService", meta.Kind);
        Assert.Equal(0, meta.Amount);
        Assert.NotNull(meta.Depends);
        Assert.Empty(meta.Depends);
    }

    [Fact]
    public void 实例数量与依赖从特性读取()
    {
        var meta = ServiceMetaResolver.Resolve(typeof(GatewayService));

        Assert.Equal(1, meta.Amount);
        Assert.Equal(["aix.Core.Tests.PlayerService"], meta.Depends);
    }

    [Fact]
    public void 相同类型两次获取是同一份缓存()
    {
        var first = ServiceMetaResolver.Resolve(typeof(PlayerService));
        var second = ServiceMetaResolver.Resolve(typeof(PlayerService));

        Assert.Same(first.Depends, second.Depends);
    }

    [Fact]
    public void 没有Service特性_抛错()
        => Assert.Throws<InvalidOperationException>(
            () => ServiceMetaResolver.Resolve(typeof(NoAttributeService)));

    [Fact]
    public void kind为空白_抛错()
        => Assert.Throws<InvalidOperationException>(
            () => ServiceMetaResolver.Resolve(typeof(BlankKindService)));

    [Fact]
    public void 实例数量为负_抛错()
        => Assert.Throws<InvalidOperationException>(
            () => ServiceMetaResolver.Resolve(typeof(BadAmountService)));
}

public class ServiceNewTests
{
    [Fact]
    public async Task 同一个id两次New拿到同一个实例()
    {
        await Runtime.StartAsync(typeof(PlayerService));

        var first = await Services.New<PlayerService, int>(1001);
        var second = await Services.New<PlayerService, int>(1001);

        Assert.Equal("aix.Core.Tests.PlayerService", first.Meta.Kind);
        Assert.Equal("1001", first.Identity);
        Assert.Equal(first.Pid, second.Pid);
    }

    [Fact]
    public async Task 不同id是不同实例()
    {
        await Runtime.StartAsync(typeof(PlayerService));

        var a = await Services.New<PlayerService, int>(1001);
        var b = await Services.New<PlayerService, int>(2002);

        Assert.NotEqual(a.Pid, b.Pid);
    }
}
