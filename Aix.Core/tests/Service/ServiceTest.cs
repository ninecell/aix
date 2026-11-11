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
        // 不写 Amount 就是单例
        Assert.Equal(Amounts.Singleton, meta.Amount);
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
        var e = Assert.Throws<Exception>(() => Meta.Resolve(typeof(NoAttributeService)));

        Assert.Contains("[Service] attribute is missing", e.Message);
    }

    [Fact]
    public void kind为空白_抛错()
    {
        var e = Assert.Throws<Exception>(() => Meta.Resolve(typeof(BlankKindService)));

        Assert.Contains("Kind", e.Message);
        Assert.Contains("whitespace", e.Message);
    }

    [Fact]
    public void 实例数量为负_抛错()
    {
        Assert.Throws<Exception>(() => Meta.Resolve(typeof(BadAmountService)));
    }
}

// 起服务要拿 logger, 进 Services 集合用它配好的 Logger
[Collection(ServicesCollection.Name)]
public class ServiceNewTests
{
    public ServiceNewTests()
    {
        // 起服务只认登记表, 先登记
        if (!Meta.Get<PlayerService>(out _)) Meta.Add(Meta.Resolve<PlayerService>());
    }

    [Fact]
    public async Task New之后_按id取回的是同一个实例()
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
        // 起过的实例整个进程都记着(同一个 id 再起会报已存在), 两条测试谁先跑不一定, id 不能和上面那条的 1001 重复
        var a = await Services.New<PlayerService>(Identity.Of(2001), null);
        var b = await Services.New<PlayerService>(Identity.Of(2002), null);

        Assert.NotEqual(a.Pid, b.Pid);
    }
}
