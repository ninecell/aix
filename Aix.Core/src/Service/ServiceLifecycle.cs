using Proto;

namespace Aix.Core.Service;

public enum Lifecycle
{
    Initializing,
    Activated,
    Deactivated,
    Stopping,
    Stopped,
}

/// <summary>
/// Service lifecycle control.
/// </summary>
public static class ServiceLifecycle
{
    public static bool IsLifecycleMessage(IContext context)
    {
        throw new NotImplementedException();
    }

    public static void HandleMessage(IContext context)
    {
        throw new NotImplementedException();
    }
}
