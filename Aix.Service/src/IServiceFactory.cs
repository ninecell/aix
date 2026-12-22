using Aix.Core;

namespace Aix.Service;

public interface IServiceFactory
{
    IServiceReference New(IServiceIdentity identity);

    IServiceReference? GetReference(IServiceIdentity identity);
}
