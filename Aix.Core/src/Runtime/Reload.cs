using System.Reflection;
using Aix.Core.Messaging;

namespace Aix.Core.Runtime;

// program hot reload

public partial class Runtime<T>
{
    internal async Task<Response> Reload(Assembly assembly)
    {
        throw new NotImplementedException();
    }
}
