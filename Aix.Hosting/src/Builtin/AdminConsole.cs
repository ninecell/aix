using Aix.Core.Service;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Builtin;

[Service(Kind = "Aix.AdminConsole", Conf = typeof(NodeSection))]
internal sealed class AdminConsole : ServiceBase
{
}
