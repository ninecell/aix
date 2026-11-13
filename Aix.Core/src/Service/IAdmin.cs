using Aix.Core.Messaging;

namespace Aix.Core.Service;

// service 的 admin 接口
// 如果要支持自定义 admin 命令处理需要实现此接口

public interface IAdmin
{
    protected internal Task<AdminResponse> Admin(AdminRequest req);
}
