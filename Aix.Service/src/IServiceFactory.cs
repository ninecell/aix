namespace Aix.Service;

public interface IServiceFactory
{
    IServiceReference New(string kind, ServiceIdentity? identity = null);
}
