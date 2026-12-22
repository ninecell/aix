using Aix.Core;

namespace Aix.Service;

public interface IServiceContext
{
    IServiceIdentity Identity { get; }

    IServiceReference Self { get; }
}
