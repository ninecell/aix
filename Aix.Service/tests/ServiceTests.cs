using Aix.Core;
using Aix.Service.Messaging;
using Xunit;

namespace Aix.Service.Tests;

// 检查服务契约能否独立于运行时使用，以及默认状态迁移是否保留旧值。
public sealed class ServiceTests
{
    // 直接检查程序集引用和泛型请求接口，避免业务代码必须引用具体 Actor 实现才能使用内置消息。
    [Fact]
    public void 服务契约不依赖Actor实现_内置请求声明回复类型()
    {
        Assert.DoesNotContain(typeof(Service).Assembly.GetReferencedAssemblies(),
            a => a.Name?.StartsWith("Proto.", StringComparison.Ordinal) == true);
        Assert.IsAssignableFrom<IRequest<InitResponse>>(new InitRequest());
        Assert.IsAssignableFrom<IRequest<AdminResponse>>(new AdminRequest());
    }

    // 新对象的初始值故意不同，便于区分复制成功和仅调用了构造函数。失败后再读取源对象，确认状态未变。
    [Fact]
    public void 新代标记的私有状态按名恢复_类型不匹配时拒绝交接()
    {
        var source = new OldCounter();
        var next = Assert.IsType<NewCounter>(source.MigrateTo(typeof(NewCounter)));
        Assert.Equal(17, next.Value);
        Assert.Throws<InvalidOperationException>(() => source.MigrateTo(typeof(IncompatibleCounter)));
        Assert.Equal(17, source.Value);
    }

    // 提供迁移前的私有计数值。
    private sealed class OldCounter : Service
    {
        [Stateful(Id = 1)] private int _value = 17;
        public int Value => _value;
    }

    // 用不同的初始值检验同名私有字段是否得到恢复。
    private sealed class NewCounter : Service
    {
        [Stateful(Id = 1)] private int _value = 1;
        public int Value => _value;
    }

    // 保留成员名和编号但改变类型，模拟无法直接迁移的状态。
    private sealed class IncompatibleCounter : Service
    {
        [Stateful(Id = 1)] private string _value { get; set; } = "";
    }
}
