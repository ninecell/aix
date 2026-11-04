using Xunit;
using Aix.Hosting.Booting;

namespace Aix.Hosting.Tests;

// StopGate: 挂住进程等三源停止信号
// Ctrl+C/SIGTERM 由系统发,单测走 Trigger 和静态 Stop 两个口
public class StopGateTests
{
    [Fact]
    public void Trigger后_Stopped完成并记下来源()
    {
        using var gate = new StopGate();
        gate.Trigger("test");

        Assert.True(gate.Stopped.IsCompleted);
        Assert.Equal("test", gate.Reason);
        Assert.True(gate.Token.IsCancellationRequested);
    }

    [Fact]
    public void 重复Trigger_第一次算数()
    {
        using var gate = new StopGate();
        gate.Trigger("first");
        gate.Trigger("second");

        Assert.Equal("first", gate.Reason);
    }

    [Fact]
    public void 静态Stop_打到当前闸()
    {
        using var gate = new StopGate();

        StopGate.Stop("admin");

        Assert.True(gate.Stopped.IsCompleted);
        Assert.Equal("admin", gate.Reason);
    }

    [Fact]
    public void Dispose后_Current清空()
    {
        var gate = new StopGate();
        gate.Dispose();

        Assert.Null(StopGate.Current);
    }

    [Fact]
    public void Dispose后Trigger_不炸()
    {
        // 信号线程晚到一拍的等价物:闸拆了才喊停
        var gate = new StopGate();
        gate.Dispose();

        gate.Trigger("late");
    }

    [Fact]
    public async Task 放行时Reason已就绪()
    {
        using var gate = new StopGate();
        string? seen = null;
        var cont = gate.Stopped.ContinueWith(_ => seen = gate.Reason);

        gate.Trigger("test");
        await cont;

        Assert.Equal("test", seen);
    }
}
