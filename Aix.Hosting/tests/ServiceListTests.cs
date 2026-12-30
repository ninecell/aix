using Xunit;
using Aix.Core;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// 按类型添加服务时，应从特性读取服务名称，并保留显式指定的依赖和权重。
public class ServiceListTests
{
    // 这些类型只提供服务声明；编辑清单不要求类型继承 Service 或能创建服务实例。
    [ServiceDescriptor("test.Alpha")]
    private sealed class Alpha;

    [ServiceDescriptor("test.Beta")]
    private sealed class Beta;

    private sealed class NotAService;

    // 故意使用无效权重，验证按类型添加再移除条目时不会提前校验权重。
    [ServiceDescriptor("test.Optional", Weight = 0)]
    private sealed class Optional;

    [Fact]
    public void 编排时只取名称_取消条目不需要解析完整服务声明()
    {
        var list = new ServiceList();
        list.Add<Optional>();
        list.Remove("test.Optional");
        Assert.Empty(list.Entries);
    }

    [Fact]
    public void 类型直装_kind从特性读_补充默认空()
    {
        var list = new ServiceList();

        list.Add<Alpha>();

        var entry = Assert.Single(list.Entries);
        Assert.Equal("test.Alpha", entry.Kind);
        Assert.Null(entry.Depends);
        Assert.Null(entry.Weight);
    }

    [Fact]
    public void 类型直装_带条目级补充()
    {
        var list = new ServiceList();

        list.Add<Beta>(depends: ["test.Alpha"], weight: 1000000);

        var entry = Assert.Single(list.Entries);
        Assert.Equal("test.Beta", entry.Kind);
        Assert.NotNull(entry.Depends);
        Assert.Equal(["test.Alpha"], entry.Depends);
        Assert.Equal(1000000, entry.Weight);
    }

    [Fact]
    public void 类型直装_非服务类报错()
    {
        var list = new ServiceList();

        var e = Assert.Throws<Exception>(() => list.Add<NotAService>());

        Assert.Contains("not a service", e.Message);
    }
}
