namespace Aix.Service.Runtime;

internal sealed partial class ServiceActor
{
    // 准备新版本并等待提交决定，返回服务是否已切换到新版。
    // 说明：取消时返回失败响应，准备或提交出错时抛出异常。未提交的候选环境都会释放。
    // 说明：等待期间邮箱不会处理下一条消息。已编码的请求留在队列中，提交后由新版解码。
    private async Task<ReloadResponse> Reload(ReloadRequest request)
    {
        var tx = request.Transaction;
        ServiceRuntime? candidate = null;
        try
        {
            if (tx.Decision.IsCompleted)
            {
                tx.Failed();
                return new ReloadResponse(false);
            }

            // 排队期间可能已经切换过版本，不能用过期的定义再次迁移状态。
            ServiceRegistry.CheckBaseline(Identity.Kind, request.Baseline);
            var previous = _runtime;
            candidate = previous.Prepare(request.Definition, _serviceContext, ++_generation);
            tx.Ready();
            if (!await tx.Decision) return new ReloadResponse(false);

            ServiceRegistry.Commit(Self, request, ref _runtime, candidate);
            // 提交成功后候选环境已在使用，不能在 finally 中释放。
            candidate = null;
            Retire(previous);
            return new ReloadResponse(true);
        }
        catch
        {
            tx.Failed();
            throw;
        }
        finally
        {
            candidate?.Dispose();
        }
    }
}
