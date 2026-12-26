using Aix.Core;

namespace Aix.Service;

// 负责创建服务实例和查找已有实例。
public interface IServiceFactory
{
    // 按指定身份创建服务实例并返回引用，不执行服务初始化。
    IServiceReference New(IServiceIdentity identity);

    // 查找指定实例的引用，未登记时返回 null。
    IServiceReference? GetReference(IServiceIdentity identity);
}
