using System.Collections.Concurrent;
using Grpc.Core;

namespace Aix.Core.Service;

// 服务初始参数封装
// 用于服务重启/停旧开新 的时候能重新获取到参数

internal sealed record Birth
{
    // service kind
    public readonly string Kind;

    // service instance identity
    public readonly Identity Identity;

    // init args
    // 避免使用 class 实例,否则会破坏热更约束:
    // 如果实例被框架层持有,那在热更之后就的类型就会无法释放
    public object? Args;

    private static readonly ConcurrentDictionary<(string, Identity), Birth> Cache = new();

    public Birth(string kind, Identity identity, object? args)
    {
        Kind = kind;
        Identity = identity;
        Args = args;

        Cache.TryAdd((Kind, Identity), this);
    }

    public static Birth Get(string kind, Identity identity)
    {
        return Cache.TryGetValue((kind, identity), out var birth)
            ? birth
            : throw new KeyNotFoundException($"Cannot find birth for service {kind}<{identity}>");
    }
}
