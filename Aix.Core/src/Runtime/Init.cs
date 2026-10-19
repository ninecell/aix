using Aix.Core.Messaging;
using Aix.Core.Service;

namespace Aix.Core.Runtime;

// init lifecycle method

public partial class Runtime<T>
{
    // init the service it self.
    internal async Task<Response> Init(InitArgs args)
    {
        throw new NotImplementedException();
    }
}
