using Aix.Core;

namespace Aix.Service;

// 提供服务运行期间使用的身份和自身引用。
public interface IServiceContext
{
    // 当前服务实例的身份。
    IServiceIdentity Identity { get; }

    // 指向当前实例的服务引用，可用来向自己发送消息。
    IServiceReference Self { get; }
}
