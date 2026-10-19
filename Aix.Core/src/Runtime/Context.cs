
using Aix.Core.Service;

namespace Aix.Core.Runtime;

// Service runtime context.
// for storing service runtime data.
using Proto;

public class Context
{
    private readonly string Kind;
    private readonly Identity Identity;

    public Context(string kind, Identity identity)
    {
        Kind = kind;
        Identity = Identity;
    }
}
