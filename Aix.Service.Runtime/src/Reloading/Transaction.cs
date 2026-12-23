namespace Aix.Service.Runtime;

// 单个邮箱的交接。就绪后由请求方决定是否提交；不把候选类型或业务异常留在票据里。
internal sealed class Transaction
{
    private readonly TaskCompletionSource<bool> _commit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<bool> ReadyTask => _ready.Task;
    internal Task<bool> Decision => _commit.Task;
    internal void Ready() => _ready.TrySetResult(true);
    internal void Failed() => _ready.TrySetResult(false);
    internal void Commit() => _commit.TrySetResult(true);
    internal void Rollback() => _commit.TrySetResult(false);
}
