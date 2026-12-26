using Xunit;
using Aix.Hosting.Booting;

namespace Aix.Hosting.Tests;

// 检查首次停止请求能否通知等待者，以及后续信号是否会覆盖停止原因。
// 说明：直接触发停止请求，不向测试进程发送系统信号。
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
        // 模拟信号处理已开始，但直到解除监听后才执行回调的情况。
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
