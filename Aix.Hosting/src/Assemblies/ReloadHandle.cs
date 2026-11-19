using System.Reflection;

namespace Aix.Hosting.Assemblies;

// 一场热更的装载侧句柄: 新程序集 + 提交/回滚
// 由 AssemblyRegistry.Upgrade 造出, 协调者(Reloader)拿它广播 ReloadRequest:
//   事务成 -> Commit 退役上行依赖组内全部旧 ALC; 败 -> Rollback 名册翻回旧条目、丢弃新 ALC
internal sealed class ReloadHandle(List<Assembly> assemblies, Action commit, Action rollback)
{
    private bool _done;

    // 上行依赖组内全部新程序集(换了的 + 没换但重装重新绑到新底层的上层), Discover 扫新类型用
    public List<Assembly> NewAssemblies { get; } = assemblies;

    // 只许落地一次: 双 Commit 会重复入退役表, Rollback-after-Commit 会翻回已退役条目
    internal void Commit()
    {
        if (_done) throw new Exception("reload handle is already settled");
        _done = true;
        commit();
    }

    internal void Rollback()
    {
        if (_done) throw new Exception("reload handle is already settled");
        _done = true;
        rollback();
    }
}
