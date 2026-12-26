namespace Aix.Service.Runtime;

// 协调单个服务的热更新，让请求方在新版准备好后决定是否提交。
// 说明：双方只传递准备结果和决定，不在这里保存业务类型或异常。
internal sealed class Transaction
{
    // 保存请求方最先作出的提交或取消决定。
    private readonly TaskCompletionSource<bool> _commit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // 保存服务报告的首次准备结果。
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // 等待新版准备完成，准备失败时结果为 false。
    internal Task<bool> ReadyTask => _ready.Task;
    // 等待请求方的决定，true 表示提交，false 表示取消。
    internal Task<bool> Decision => _commit.Task;
    // 通知请求方新版已准备好。
    internal void Ready() => _ready.TrySetResult(true);
    // 通知请求方新版未能就绪，不覆盖已报告的结果。
    internal void Failed() => _ready.TrySetResult(false);
    // 允许服务尝试切换到新版。
    // 注意：服务仍需核对当前定义，发出决定不代表已经切换成功。
    internal void Commit() => _commit.TrySetResult(true);
    // 取消尚未决定是否提交的更新。
    internal void Rollback() => _commit.TrySetResult(false);
}
