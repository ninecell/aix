namespace Aix.Core.Service;

public enum Lifecycle
{
    // 服务自身初始化
    // 会在 proto.Actor 实例在收到 Started 消息时，调用该 service class 的 init 方法
    Inited,

    //
    Activated,
    Deactivated,
    Stopping,
    Stopped
}
