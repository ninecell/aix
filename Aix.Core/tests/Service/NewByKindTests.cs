using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

[Service(Kind = "Tests.ByKindService")]
internal sealed class ByKindService : ServiceBase;

// 按 kind 字符串起服务:编排清单(orchestration)里只有字符串,框架侧拿不到类型
[Collection(ServicesCollection.Name)]
public sealed class NewByKindTests
{
    private const string Kind = "Tests.ByKindService";

    public NewByKindTests()
    {
        if (!Meta.Get<ByKindService>(out _)) Meta.Add(Meta.Resolve<ByKindService>());
    }

    [Fact]
    public async Task 按kind起单例服务_成功登记_再起报已存在()
    {
        var reference = await Services.New(Kind);

        Assert.Equal(Kind, reference.Kind);
        Assert.Equal(Identity.Default, reference.Identity);
        Assert.True(Reference.Exists(Kind, reference.Identity));

        var e = await Assert.ThrowsAsync<Exception>(() => Services.New(Kind));

        Assert.Contains("already exists", e.Message);
    }

    [Fact]
    public async Task 未知kind_报错()
    {
        var e = await Assert.ThrowsAsync<Exception>(() => Services.New("Tests.NoSuchService"));

        Assert.Contains("not registered", e.Message);
    }
}
