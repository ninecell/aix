using Aix.Core.Service;

namespace Aix.Hosting.Booting;

[Service(Kind = "Aix.Bootstrapper")]
internal sealed class Bootstrapper : ServiceBase
{
}
