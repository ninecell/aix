using System.Runtime.InteropServices;

namespace Aix.Hosting.Booting;

// 接收节点的停止信号，通知等待停服的代码。
// 说明：每轮只接受第一个信号，来源可以是 Ctrl+C、Linux 终止信号或程序内的停止请求。
internal sealed class StopGate : IDisposable
{
    // 解除各个信号监听时要执行的操作。
    private readonly List<Action> _unwire = [];
    // 收到本轮停止信号时取消的令牌源。
    private CancellationTokenSource _cts = new();

    // 用于通知本轮所有等待者已收到停止信号。
    private TaskCompletionSource _stopped =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // 标记本轮是否已收到停止信号，防止并发请求覆盖首次停止的原因。
    private int _triggered;

    // 开始接收控制台和操作系统发出的停服信号。
    internal StopGate()
    {
        Console.CancelKeyPress += OnCancelKeyPress;
        _unwire.Add(() => Console.CancelKeyPress -= OnCancelKeyPress);

        if (OperatingSystem.IsLinux())
        {
            var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                Trigger("sigterm");
            });
            _unwire.Add(sigterm.Dispose);
        }

        Current = this;
    }

    // 当前接收停止信号的实例，未注册时为 null。
    internal static StopGate? Current { get; private set; }

    // 本轮收到停止信号时取消的令牌。
    internal CancellationToken Token => _cts.Token;

    // 在本轮首次收到停止信号时完成的任务。
    internal Task Stopped => _stopped.Task;

    // 最近一次被接受的停止请求的原因。
    internal string Reason { get; private set; } = "";

    // 解除信号监听，若本实例仍是当前实例则清除引用。
    public void Dispose()
    {
        foreach (var unwire in _unwire) unwire();
        _unwire.Clear();
        if (ReferenceEquals(Current, this)) Current = null;
        // 解除监听后，已经开始处理的信号仍可能调用 Cancel，不能在这里释放令牌源。
    }

    // 请求当前节点停止，未注册监听时不做任何操作。
    internal static void Stop(string reason)
    {
        Current?.Trigger(reason);
    }

    // 记录本轮第一个停止请求的原因，并通知所有等待者。
    internal void Trigger(string reason)
    {
        if (Interlocked.Exchange(ref _triggered, 1) != 0) return;
        // 等待者恢复执行时，停止原因和令牌状态必须已经更新。
        Reason = reason;
        _cts.Cancel();
        _stopped.TrySetResult();
    }

    // 停服失败后开始新一轮监听，允许下一次信号触发重试。
    // 注意：下一轮使用新的令牌和任务，已发出的令牌仍保持取消状态。
    internal void Rearm()
    {
        _triggered = 0;
        _cts = new CancellationTokenSource();
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // 每轮首次按 Ctrl+C 时请求正常停服。
    // 注意：本轮信号已被处理且尚未重新监听时，再按 Ctrl+C 会交给系统处理，可能直接终止进程。
    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        if (Stopped.IsCompleted) return;

        e.Cancel = true;
        Trigger("ctrl+c");
    }
}
