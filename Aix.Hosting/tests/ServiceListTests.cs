using Xunit;
using Aix.Core.Service;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// ServiceList.Add<T>:类型直装,kind 从 [Service] 特性读,补充走具名参数
public class ServiceListTests
{
    // 测试内嵌类不进任何 manifest,不会被装载扫描,只当特性载体用
    [Service(Kind = "test.Alpha")]
    private sealed class Alpha;

    [Service(Kind = "test.Beta")]
    private sealed class Beta;

    private sealed class NotAService;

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

        var e = Assert.Throws<InvalidOperationException>(() => list.Add<NotAService>());

        Assert.Contains("not a service", e.Message);
    }
}
