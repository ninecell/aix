namespace Aix.Core.Service;

/// <summary>
/// 服务引用。
/// </summary>
public partial class ServiceReference
{
    public ServiceReference(ServiceMeta meta)
    {
        Meta = meta;
    }

    public ServiceMeta Meta { get; }
}