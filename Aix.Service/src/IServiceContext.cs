namespace Aix.Service;

public interface IServiceContext
{
    string Kind { get; }
    ServiceIdentity Identity { get; }
}
