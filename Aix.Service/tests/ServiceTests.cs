using Aix.Core;
using Aix.Service.Messaging;
using Xunit;

namespace Aix.Service.Tests;

public sealed class ServiceTests
{
    [Fact]
    public void 服务契约不依赖Actor实现_内置请求声明回复类型()
    {
        Assert.DoesNotContain(typeof(Service).Assembly.GetReferencedAssemblies(),
            a => a.Name?.StartsWith("Proto.", StringComparison.Ordinal) == true);
        Assert.IsAssignableFrom<IRequest<InitResponse>>(new InitRequest());
        Assert.IsAssignableFrom<IRequest<AdminResponse>>(new AdminRequest());
    }

    [Fact]
    public void 新代标记的私有状态按名恢复_类型不匹配时拒绝交接()
    {
        var source = new OldCounter();
        var next = Assert.IsType<NewCounter>(source.MigrateTo(typeof(NewCounter)));
        Assert.Equal(17, next.Value);
        Assert.Throws<InvalidOperationException>(() => source.MigrateTo(typeof(IncompatibleCounter)));
        Assert.Equal(17, source.Value);
    }

    private sealed class OldCounter : Service
    {
        [Stateful(Id = 1)] private int _value = 17;
        public int Value => _value;
    }

    private sealed class NewCounter : Service
    {
        [Stateful(Id = 1)] private int _value = 1;
        public int Value => _value;
    }

    private sealed class IncompatibleCounter : Service
    {
        [Stateful(Id = 1)] private string _value { get; set; } = "";
    }
}
