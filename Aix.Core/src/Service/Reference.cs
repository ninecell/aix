using System.Collections.Concurrent;
using Aix.Core.Messaging;
using Proto;

namespace Aix.Core.Service;

/// <summary>
/// 服务引用。
/// </summary>
public partial class Reference
{

    // reference cache
    private static readonly ConcurrentDictionary<(string, Identity), Reference> Cache = new();

    // internal 构造：PID 是 proto.actor 的类型，不能出现在公共 API(硬性边界 #1)。
    internal Reference(string kind, Identity identity, PID pid)
    {
        Kind = kind;
        Identity = identity;
        Pid = pid;
    }

    #region Properties

    public string Kind { get; init; }

    /// <summary>
    /// 服务实例唯一标识(identity 的字符串形式)。
    /// </summary>
    public Identity Identity { get; }

    /// <summary>
    /// 实例的 actor 地址。internal：PID 是 proto.actor 的类型，不进公共 API。
    /// </summary>
    internal PID Pid { get; }

    #endregion

    #region static api methods

    public static bool Exists(string kind, Identity identity)
    {
        return Cache.TryGetValue((kind, identity), out _);
    }

    internal static Reference GetOrAdd(string kind, Identity identity, PID pid)
        =>Cache.GetOrAdd((kind, identity), _ => new(kind, identity, pid));

    public static void Add(Reference r)
    {
        Cache.TryAdd((r.Kind,r.Identity),r);
    }

    #endregion


    #region message api methods

    public void Send(Request req)
    {
        throw new NotImplementedException();
    }

    public async Task<T> Call<T>(Request<T> req, TimeSpan? timeout = null) where T : Response
    {
        throw new NotImplementedException();
    }

    public T CallAsync<T>(Request<T> req) where T:Response
    {
        throw new NotImplementedException();
    }
    #endregion
}
