using System.Runtime.InteropServices;

namespace Aix.Hosting.Booting;

// 挂住进程等停止信号:三个来源汇到这一处——
//   Ctrl+C(控制台)、SIGTERM(Linux 上 systemd/kill 的常规停法)、Stop(框架内部,管理口以后从这进)
// 谁先来听谁的;Booter.Run 起服务前挂上、退出前拆掉,当前这张闸在 StopGate.Current 上
internal sealed class StopGate : IDisposable
{
    private readonly List<Action> _unwire = [];
    private CancellationTokenSource _cts = new();

    private TaskCompletionSource _stopped =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // 0=还没人喊停;Interlocked 换成 1 的那一次是第一枪
    private int _triggered;

    internal StopGate()
    {
        Console.CancelKeyPress += OnCancelKeyPress;
        _unwire.Add(() => Console.CancelKeyPress -= OnCancelKeyPress);

        // Windows 上没有 SIGTERM 可注册,不挂这条线(开发机本来就是停了重启,不走信号)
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

    internal static StopGate? Current { get; private set; }

    // 停止一路传下去的令牌:服务收尾握手落地后,各服务拿它协作停
    internal CancellationToken Token => _cts.Token;

    // 挂住等放行:Trigger 过一次就完成
    internal Task Stopped => _stopped.Task;

    // 先到的那次算数,Reason 记的是它
    internal string Reason { get; private set; } = "";

    public void Dispose()
    {
        foreach (var unwire in _unwire) unwire();
        _unwire.Clear();
        if (ReferenceEquals(Current, this)) Current = null;
        // cts 故意不销毁:信号线程可能晚到一拍还在 Trigger 里 Cancel,销毁了当场炸
        // (没挂定时器的 cts 不占要回收的资源,不销毁不漏)
    }

    // 框架内部喊停:管理口命令这类以后从这进
    internal static void Stop(string reason)
    {
        Current?.Trigger(reason);
    }

    // 三个来源共用的入口:第一个到的放行,后来的忽略
    internal void Trigger(string reason)
    {
        if (Interlocked.Exchange(ref _triggered, 1) != 0) return;
        // 先把状态放好再放行:等着的线程拿到手时 Reason/Token 都得是齐的
        Reason = reason;
        _cts.Cancel();
        _stopped.TrySetResult();
    }

    // 重新武装:停服失败后，重置状态，以便后续再次触发停服指令
    internal void Rearm()
    {
        _triggered = 0;
        _cts = new CancellationTokenSource();
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        // 已经在收尾了还按 Ctrl+C = 嫌收尾慢,不拦了,让系统强杀
        if (Stopped.IsCompleted) return;

        // 拦下"当场杀进程"的默认动作,走我们的收尾:冲日志、按 0 退出
        e.Cancel = true;
        Trigger("ctrl+c");
    }
}
