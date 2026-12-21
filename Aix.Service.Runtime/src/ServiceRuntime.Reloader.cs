using Aix.Core.Reloading;
using Aix.Core.Service;

namespace Aix.Service.Runtime;

public partial class ServiceRuntime
{
    // 热更流程：
    // 热更必须保证 所有服务都成功才算成功
    // 为了保证热更事务完整性，热更流程分为3阶段：
    // 1. 新程序集加载阶段：由热更统筹者根据热更名单，加载新的程序集
    // 2. prepare: 通知各服务进入热更准备阶段
    //    - 创建新的服务实例，将旧实例中的状态数据迁移到新实例
    //    - 等待统筹者的提交指令
    // 3. submit: prepare 阶段所有服务都成功之后，由统筹者通知所有服务提交
    //    - submit 只是将新服务实例替换老服务实例的过程，所以出错概率极低
    //    rollback: 一旦有服务在 prepare 阶段失败，则统一回滚，释放临时对象
    private async Task<ReloadResponse> Reload(ReloadRequest request)
    {
        var tx = request.Transaction;
        var ticket = request.Ticket;

        // 本服务的类在默认加载上下文里(框架侧的服务)，没有新版本可换，直接返回成功。
        // 是否参与热更只看类所在程序集位于哪一侧，没有按服务关闭热更的开关(见 Reference.Reloadable)
        if (!Transfer.IsHot(_service.GetType()))
        {
            ticket.Ready();
            return new ReloadResponse(true);
        }

        // 当某些服务(A)的消息堆积，导致执行这条热更请求时，热更事务已经超时(30秒)
        // 此时其他服务都已经回滚(因为迟迟等不到 A 的热更结果)，新程序集已经卸载
        // 所以此时 A 服务也要跳过热更流程，避免白执行一次
        if (tx.WaitForCommit().IsCompleted)
        {
            ticket.Done();
            return new ReloadResponse(false);
        }

        // ---- prepare ----
        ServiceBase candidate;
        Dictionary<Type, Handler> handlers;
        try
        {
            candidate = _service.MigrateTo(ticket.ServiceClass);
            handlers = BuildHandlers(ticket.ServiceClass);
            // 本服务热更工单的状态标记为就绪
            // 等待热更 提交 通知
            ticket.Ready();
        }
        catch (Exception e)
        {
            ticket.Failed(e);
            throw;
        }

        // 等事务通知
        var commit = await request.Transaction.WaitForCommit();
        // commit = true: 所有服务的 prepare 阶段都成功
        // 每个服务开始 用新对象替换老对象
        // 否则不进行对象替换，等方法执行完，临时对象会被释放
        if (commit)
        {
            _service = candidate;
            _handlers = handlers;
        }

        ticket.Done();
        return new ReloadResponse(commit);
    }
}
