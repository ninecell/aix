using Aix.Core.Service;

namespace Aix.Core.Reloading;

// 热更事务

public sealed class Transaction
{
    // 一次热更的事务句柄
    // 由热更协调者创建，随 ReloadRequest 消息传递
    private readonly TaskCompletionSource<bool> _commit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // 协调者：广播提交信号
    public void Commit()
    {
        _commit.TrySetResult(true);
    }

    public void Rollback()
    {
        _commit.TrySetResult(false);
    }

    // 服务侧：冻结在这里等提交信号
    internal Task<bool> WaitForCommit()
    {
        return _commit.Task;
    }
}

// 热更票据，每个服务一个
public sealed class ReloadTicket(string kind, Identity identity, Type serviceClass)
{
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);


    public string Kind { get; } = kind;
    public Identity Identity { get; } = identity;
    public Type ServiceClass { get; } = serviceClass;

    public string Name => $"{Kind}.{Identity}";

    // prepare 阶段的异常
    public Exception? Error { get; private set; }

    // prepare 阶段的标识位
    public Task<bool> ReadyTask => _ready.Task;

    // submit 阶段的标识位
    public Task DoneTask => _done.Task;


    internal void Ready()
    {
        _ready.TrySetResult(true);
    }

    internal void Failed(Exception e)
    {
        Error = e;
        _ready.TrySetResult(false);
        // 失败了的不再走 submit
        _done.TrySetResult();
    }

    internal void Done()
    {
        _done.TrySetResult();
    }
}
