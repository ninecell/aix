using Proto;

namespace Aix.Core.Service;

/// <summary>
/// 服务引用。
/// </summary>
public partial class Reference
{
    // internal 构造：PID 是 proto.actor 的类型，不能出现在公共 API(硬性边界 #1)。
    internal Reference(Meta meta, Identity identity, PID pid)
    {
        Meta = meta;
        Identity = identity;
        Pid = pid;
    }

    public Meta Meta { get; }

    /// <summary>
    /// 服务实例唯一标识(identity 的字符串形式)。
    /// </summary>
    public Identity Identity { get; }

    /// <summary>
    /// 实例的 actor 地址。internal：PID 是 proto.actor 的类型，不进公共 API。
    /// </summary>
    internal PID Pid { get; }
}
