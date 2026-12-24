namespace Aix.Service.Runtime;

internal sealed partial class ServiceActor
{
    // 等待决定期间不取下一条消息。排队的请求仍是字节，提交后才由新一代解码。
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

            // 排队期间可能已有别的换代提交，过期请求不能再触发业务迁移。
            ServiceRegistry.CheckBaseline(Identity.Kind, request.Baseline);
            var previous = _runtime;
            candidate = previous.Prepare(request.Definition, _serviceContext, ++_generation);
            tx.Ready();
            if (!await tx.Decision) return new ReloadResponse(false);

            ServiceRegistry.Commit(Self, request, ref _runtime, candidate);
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
