using Aix.Core;
using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

// define a service.
[Service(Kind = "Tests.PlayerService")]
public partial class PlayerService : ServiceBase
{
    public static void Test()
    {
    }
}

[Service(Kind = "Tests.GatewayService", Depends = ["Tests.PlayerService"])]
internal sealed class GatewayService : ServiceBase;

// Kind 是空白串，用来验证启动期校验。
[Service(Kind = "   ")]
internal sealed class BlankKindService : ServiceBase;

// Amount 是负数，用来验证启动期校验。
[Service(Kind = "Tests.BadAmountService", Amount = -1)]
internal sealed class BadAmountService : ServiceBase;

// 没挂 [Service] 特性的普通类。
internal sealed class NoAttributeService : ServiceBase;

public class MetaTests
{
    [Fact]
    public void 默认值取回kind与空依赖()
    {
        var meta = Meta.Resolve(typeof(PlayerService));

        Assert.Equal("Tests.PlayerService", meta.Kind);
        Assert.Equal(0, meta.Amount);
        Assert.NotNull(meta.Depends);
        Assert.Empty(meta.Depends);
    }

    [Fact]
    public void 实例数量与依赖从特性读取()
    {
        var meta = Meta.Resolve(typeof(GatewayService));

        Assert.Equal(1, meta.Amount);
        Assert.Equal(["Tests.PlayerService"], meta.Depends);
    }

    [Fact]
    public void 没有Service特性_抛错()
    {
        Assert.Throws<InvalidOperationException>(() => Meta.Resolve(typeof(NoAttributeService)));
    }

    [Fact]
    public void kind为空白_抛错()
    {
        Assert.Throws<InvalidOperationException>(() => Meta.Resolve(typeof(BlankKindService)));
    }

    [Fact]
    public void 实例数量为负_抛错()
    {
        Assert.Throws<InvalidOperationException>(() => Meta.Resolve(typeof(BadAmountService)));
    }
}

public class ServiceNewTests
{
    [Fact]
    public async Task 同一个id两次New拿到同一个实例()
    {
        // New 自己就是启动入口,直接往 Services.System 里 spawn;
        // 重复 id 再 New 会抛错,已有实例走 Reference.Of 取回
        var first = await Services.New<PlayerService>(Identity.Of(1001), null);
        var second = Reference.Of<PlayerService>(Identity.Of(1001));

        Assert.Equal("Tests.PlayerService", first.Kind);
        Assert.Equal("1001", first.Identity.ToString());
        Assert.Equal(first.Pid, second.Pid);
    }

    [Fact]
    public async Task 不同id是不同实例()
    {
        var a = await Services.New<PlayerService>(Identity.Of(1001), null);
        var b = await Services.New<PlayerService>(Identity.Of(2002), null);

        Assert.NotEqual(a.Pid, b.Pid);
    }
}
