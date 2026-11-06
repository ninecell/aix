using Aix.Core.Service;

namespace Aix.Hosting.Builtin;

// service manager

[Service(Kind = "Aix.ServiceManager")]
internal class ServiceManager : ServiceBase
{
    // 服务初始化
    protected override Task<int> Init(InitArgs args)
    {
        throw new NotImplementedException();
    }
}
