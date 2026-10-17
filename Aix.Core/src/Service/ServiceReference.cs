using Proto;

namespace Aix.Core.Service;

/// <summary>
/// 服务引用。
/// </summary>
public partial class ServiceReference
{
    /// <summary>
    /// 引用一个还没激活的实例(Ref 用)：只带 kind 元数据和 identity，实例可能还没造出来。
    /// </summary>
    public ServiceReference(ServiceMeta meta, string identity)
    {
        Meta = meta;
        Identity = identity;
    }

    // internal 构造：PID 是 proto.actor 的类型，不能出现在公共 API(硬性边界 #1)。
    internal ServiceReference(ServiceMeta meta, string identity, PID pid)
    {
        Meta = meta;
        Identity = identity;
        Pid = pid;
    }

    public ServiceMeta Meta { get; }

    /// <summary>
    /// 服务实例唯一标识(identity 的字符串形式)。
    /// </summary>
    public string Identity { get; }

    /// <summary>
    /// 实例的 actor 地址。internal：PID 是 proto.actor 的类型，不进公共 API。
    /// </summary>
    internal PID Pid { get; }
}
