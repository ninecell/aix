namespace Aix.Alc;

// 限制一组环境在公开前只能相互借用。授权依据是范围对象本身，不是环境编号或名称。
// 注意：范围不持有环境。创建者负责释放各环境，撤销授权不影响已经建立的借用。
internal sealed class SharingScope : IDisposable
{
    private enum State { Preparing, Published, Cancelled }

    // 协调开始创建与公开，避免尚未完成创建的成员被提前公开。
    private readonly Lock _gate = new();
    private volatile State _state;
    private int _creating;

    // 在同一范围内创建提供方或使用者，公开或取消后不再接收新成员。
    internal AssemblyContext CreateContext(AssemblyPlan plan, string name)
    {
        return ContextRegistry.Create(plan, ContextRegistry.NewIdentity(name), allowSharing: false, this);
    }

    // 创建开始后禁止公开，避免未完成的环境被其他使用者取得。
    internal void BeginCreation()
    {
        lock (_gate)
        {
            CheckPreparing();
            _creating++;
        }
    }

    // 以创建结束时的决定为准。取消先完成时由创建过程清理，之后取消则由调用者释放。
    internal bool EndCreation()
    {
        lock (_gate)
        {
            _creating--;
            return _state == State.Preparing;
        }
    }

    // 取得受限导出。其他环境拿到描述后，仍须在创建时通过借用检查。
    internal AssemblyExport Export(AssemblyContext provider, string name)
    {
        CheckPreparing();
        return provider.Export(name, this);
    }

    // 判断是否允许本次新借用。公开后仍需由提供方检查自身是否已退役。
    internal bool Allows(SharingScope? requester)
    {
        var state = _state;
        return state == State.Published || state == State.Preparing && requester == this;
    }

    // 一次性公开范围内的共享来源，不改变已建立的装载计划和实例。
    internal void Publish()
    {
        lock (_gate)
        {
            CheckPreparing();
            if (_creating != 0) throw new InvalidOperationException("Context creation in progress");
            _state = State.Published;
        }
    }

    // 撤销尚未公开的范围，已公开的导出仍然有效。
    public void Dispose()
    {
        lock (_gate)
        {
            if (_state == State.Preparing) _state = State.Cancelled;
        }
    }

    private void CheckPreparing()
    {
        if (_state != State.Preparing) throw new InvalidOperationException("Sharing scope already closed");
    }
}
