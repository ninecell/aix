using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Aix.Core.Service;
using Proto;
using Proto.Cluster;
using Proto.Cluster.SingleNode;
using Proto.Remote;
using Proto.Remote.GrpcNet;

namespace Aix.Core;

/// <summary>
/// 进程内的运行时：持有唯一的 actor 系统和一个单节点 cluster。
/// 启动时扫描程序集里所有挂 [Service] 的类，把它们的 kind 注册进 cluster；
/// 之后 <see cref="Services"/> 的激活请求都由它转发给 cluster。
/// 整个类是 internal 的：proto.actor 的类型不进公共 API。
/// </summary>
internal static class Runtime
{
    private static readonly object Gate = new();
    private static Task<Cluster>? _start;

    /// <summary>
    /// 启动运行时并注册程序集里所有挂 [Service] 的服务。
    /// 只在第一次调用时生效，之后再调用直接返回同一个启动任务，不会启动第二份。
    /// </summary>
    /// <param name="assemblies">要扫描 [Service] 类的程序集。</param>
    public static Task<Cluster> StartAsync(params Assembly[] assemblies)
        => StartAsync(assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsDefined(typeof(ServiceAttribute), inherit: false))
            .Distinct()
            .ToArray());

    /// <summary>
    /// 启动运行时并注册指定的服务类型。只想注册个别服务、不扫整个程序集时用这个。
    /// 只在第一次调用时生效。
    /// </summary>
    /// <param name="serviceTypes">挂 [Service] 的服务类。</param>
    public static Task<Cluster> StartAsync(params Type[] serviceTypes)
    {
        lock (Gate)
        {
            _start ??= StartCore(serviceTypes);
        }

        return _start;
    }

    private static async Task<Cluster> StartCore(Type[] serviceTypes)
    {
        var config = ClusterConfig.Setup("aix", new SingleNodeProvider(), new SingleNodeLookup());

        var kinds = new HashSet<string>();
        foreach (var type in serviceTypes)
        {
            var meta = ServiceMetaResolver.Resolve(type);
            if (!kinds.Add(meta.Kind))
            {
                throw new InvalidOperationException(
                    $"Duplicate service kind '{meta.Kind}': kind must be unique across all services.");
            }

            config = config.WithClusterKind(meta.Kind, ServiceActor.CreateProps(meta));
        }

        var system = new ActorSystem();

        // Cluster 强制要求配 Remote（源码 Cluster.cs:150），单进程也得起；
        // 绑 localhost 随机端口，纯为满足 cluster，不用它对外通信。
        _ = new GrpcNetRemote(system, RemoteConfig.BindToLocalhost());

        var cluster = new Cluster(system, config);
        await cluster.StartMemberAsync();

        return cluster;
    }

    /// <summary>
    /// 按 kind + identity 激活服务实例；该 identity 已有实例时直接复用，返回同一个实例。
    /// </summary>
    /// <param name="kind">服务类型字符串。</param>
    /// <param name="identity">实例唯一标识字符串。</param>
    /// <exception cref="InvalidOperationException">运行时未启动，或激活失败。</exception>
    public static async Task<PID> ActivateAsync(string kind, string identity)
    {
        if (_start is null)
        {
            throw new InvalidOperationException(
                "Runtime is not started. Call Runtime.StartAsync(assemblies...) first.");
        }

        var cluster = await _start;
        var pid = await cluster.GetAsync(ClusterIdentity.Create(identity, kind), CancellationToken.None);

        return pid ?? throw new InvalidOperationException($"Failed to activate service '{kind}/{identity}'.");
    }
}
