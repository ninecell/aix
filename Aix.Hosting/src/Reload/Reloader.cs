using System.Diagnostics;
using Aix.Core;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Assemblies;
using Aix.Logging;
using Microsoft.Extensions.Logging;
using Meta = Aix.Core.Service.Meta;

namespace Aix.Hosting.Reload;

// reload facade
public class Reloader
{
    // 正常热更毫秒级，这里预备30秒冗余
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly ILogger Logger = Logging.Logger.Create<Reloader>();

    // 入参是 AssemblyRegistry.Upgrade 的句柄: 上行依赖组已装好、名册已翻新(ReloadRequest 必须在名册翻新后发,
    // prepare 阶段 JIT 解析到的才是新代码); 事务成败由 handle 落地——Commit 退役旧 ALC / Rollback 翻回
    internal static async Task<bool> Reload(ReloadHandle handle)
    {
        Logger.Info("reloader: begin");

        // scan services from new assemblies
        var metas = Services.Discover(handle.NewAssemblies);
        Logger.Info("reloader: services discovered in new assemblies:{n}", metas.Count);

        var tx = new Transaction();
        var tickets = CreateTickets(metas);
        var ok = await StartTransaction(tx, tickets);

        // 失败: 名册翻回旧条目, 新 ALC 丢弃
        if (!ok)
        {
            handle.Rollback();
            await DrainDone(tickets, Timeout);
            return false;
        }

        // 成功: 替换程序集
        foreach (var meta in metas) Meta.Replace(meta.Value);
        handle.Commit();
        return true;
    }

    // 放弃后 等冻结的服务醒来收尾
    private static async Task DrainDone(List<ReloadTicket> tickets, TimeSpan timeout)
    {
        try
        {
            await Task.WhenAll(tickets.Select(t => t.DoneTask)).WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            foreach (var t in tickets.Where(t => !t.DoneTask.IsCompleted))
                Logger.Error("reloader: {name} reload straggler, mailbox still frozen", t.Name);
        }
    }

    private static List<ReloadTicket> CreateTickets(IReadOnlyDictionary<string, Meta> metas)
    {
        var tickets = Reference
            .All()
            .Where(r => r.Reloadable)
            .Select(r =>
                {
                    // 热更只能更代码，不能 创建/销毁 服务
                    // 如果在新的 assemblies 里面，某些服务类没有了，会报错
                    metas.TryGetValue(r.Kind, out var meta);
                    return new ReloadTicket(r.Kind, r.Identity, meta.Class);
                }
            )
            .ToList();
        return tickets;
    }

    private static async Task<bool> StartTransaction(Transaction tx, List<ReloadTicket> tickets)
    {
        var watch = Stopwatch.StartNew();

        // 1. 并行给所有服务发送热更指令
        foreach (var t in tickets)
        {
            var r = Reference.Get(t.Kind, t.Identity)!;
            Logger.Info("reloader: notify service {kind}.{id} prepare reload", r.Kind, t.Identity);
            r.Send(new ReloadRequest(tx, t));
        }

        // 2. 等所有 ready 或超时
        List<ReloadTicket> fails;
        try
        {
            await Task.WhenAll(tickets.Select(t => t.ReadyTask)).WaitAsync(Timeout);
            fails = [.. tickets.Where(t => t.Error is not null)];
        }
        // 超时视为失败
        catch (TimeoutException)
        {
            fails = [.. tickets.Where(t => !t.ReadyTask.IsCanceled || t.Error is not null)];
        }

        if (fails.Count <= 0)
        {
            tx.Commit();
            await Task.WhenAll(tickets.Select(t => t.DoneTask)).WaitAsync(Timeout);
            Logger.Info("reloader: reload transaction success. time used:{t}", watch.Elapsed.TotalMilliseconds);
            return true;
        }

        foreach (var t in fails)
            Logger.Error("reloader: {name} reload prepare failed: {error}", t.Name, t.Error);
        tx.Rollback();
        return false;
    }
}
