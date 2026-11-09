using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

// 形状检查用的几个类故意不挂 [Service]: CheckShape 不看特性, 不挂就不会被当成服务登记进表
internal sealed class GoodShape : ServiceBase;

internal abstract class AbstractShape : ServiceBase;

internal sealed class GenericShape<T> : ServiceBase;

internal sealed class NoParameterlessCtorShape(int id) : ServiceBase
{
    public int Id => id;
}

internal sealed class NotAService;

public class DiscoverTests
{
    [Fact]
    public void 形状检查_合格的服务类通过()
    {
        Services.CheckShape(typeof(GoodShape));
    }

    [Theory]
    [InlineData(typeof(NotAService), "must derive ServiceBase")]
    [InlineData(typeof(AbstractShape), "abstract")]
    [InlineData(typeof(GenericShape<>), "generic")]
    [InlineData(typeof(NoParameterlessCtorShape), "parameterless constructor")]
    public void 形状检查_造不出实例的类当场报错(Type type, string reason)
    {
        var e = Assert.Throws<Exception>(() => Services.CheckShape(type));
        Assert.Contains(reason, e.Message);
    }

    [Fact]
    public void 登记_kind重复时报错带上两边的类名()
    {
        // 登记表是进程级的, 用一次性的 kind, 不和别的测试撞
        var kind = $"Tests.Duplicate.{Guid.NewGuid():N}";
        Meta.Add(new Meta { Kind = kind, Class = typeof(GoodShape) });

        var e = Assert.Throws<Exception>(() => Meta.Add(new Meta { Kind = kind, Class = typeof(NotAService) }));
        Assert.Contains(nameof(GoodShape), e.Message);
        Assert.Contains(nameof(NotAService), e.Message);
    }
}
