using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Builtin;

[Service(Kind = "Aix.AdminConsole", Conf = typeof(NodeSection))]
internal sealed class AdminConsole : ServiceBase
{
    protected override Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 本服务不热更
        return Task.FromResult(new ReloadResponse(true));
    }
}
