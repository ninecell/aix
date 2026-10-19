using Aix.Core.Messaging;
using Proto;
using MessageContext = Proto.IContext;

namespace Aix.Core.Runtime;

// service message dispatcher

public partial class Runtime<T>
{
    internal async Task<Response> Dispatch(MessageContext context)
    {
        throw new NotImplementedException();
    }
}
