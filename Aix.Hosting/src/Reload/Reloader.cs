using System.Diagnostics;
using System.Reflection;
using Aix.Core;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Loading;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Reload;

// reload facade
public class Reloader
{
    // 正常热更毫秒级，这里预备30秒冗余
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly ILogger Logger = Logging.Logger.Create<Reloader>();

    public static async Task<bool> Reload(List<Assembly> newAssemblies)
    {
        Logger.Info("reloader: begin");

        // 只有 app 的程序集可以热更
        var oldAssemblies = AppAssemblies.Assemblies();

        // scan services from new assemblies
        var metas = Services.Discover(newAssemblies);
        Logger.Info("reloader: services discovered in new assemblies:{n}", metas.Count);

        var tx = new Transaction();
        var tickets = CreateTickets(metas);
        var ok = await StartTransaction(tx, tickets);

        // 失败: 新包整包卸掉
        if (!ok)
        {
            ReleaseAssemblies(newAssemblies);
            await DrainDone(tickets, Timeout);
            return false;
        }

        // 成功: 替换程序集
        foreach (var meta in metas) Meta.Replace(meta.Value);
        ReleaseAssemblies(oldAssemblies);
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

    private static void ReleaseAssemblies(List<Assembly> assemblies)
    {
        foreach (var a in assemblies)
            Transfer.Forget(a);
        Unload(assemblies);
    }
}
